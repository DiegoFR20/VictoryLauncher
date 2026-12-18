using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using VictoryLauncher.Application.Interfaces;
using VictoryLauncher.Desktop;
using Localization = VictoryLauncher.Desktop.Localization;
using VictoryLauncher.Desktop.ViewModels;
using VictoryLauncher.Domain.Models;
using VictoryLauncher.Infrastructure.Engine;
using VictoryLauncher.Infrastructure.Services;

namespace VictoryLauncher.IntegrationTests;

public partial class LauncherTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("VictoryTests-").FullName;
    private string FilePath => Path.Combine(_root, "config", "settings.json");
    private GameSettings Settings => new() { GameDirectory = Path.Combine(_root, "game folder"), EngineDirectory = _root };
    public void Dispose() => Directory.Delete(_root, true);

    [Fact]
    public void JsonRoundTripAndRecovery()
    {
        var store = new JsonSettingsService(FilePath);
        Assert.Equal(60, store.Load().FrameRate);
        var settings = Settings;
        settings.FrameRate = 30;
        store.Save(settings);
        Assert.Equal(30, store.Load().FrameRate);
        store.Save(Settings);
        Assert.Equal(60, store.Load().FrameRate);
        File.WriteAllText(FilePath, "{broken");
        Assert.Throws<System.Text.Json.JsonException>(() => store.Save(Settings));
        Assert.Equal("{broken", File.ReadAllText(FilePath));
    }

    [Fact]
    public void BuildsCommandsWithoutTouchingDisk()
    {
        CultureInfo.CurrentCulture = new("pt-BR");
        var factory = new RdnaEnvironmentFactory();
        var play = factory.CreateLaunch(Settings);
        var warm = factory.CreateWarm(Settings, 8);
        Assert.Equal(new[] { "run", Path.Combine(Settings.GameDirectory, "game_scarlett_master.exe"), "--execute", "--console", "series-x" }, play.ArgumentList);
        Assert.Equal(new[] { "prepare-shaders", "--pipelines", "--jobs", "8", Settings.GameDirectory }, warm.ArgumentList);
        foreach (var info in new[] { play, warm })
        {
            Assert.Equal(Path.Combine(_root, "bin"), info.WorkingDirectory);
            Assert.Equal("0.6666666666666666", info.Environment["LARP_UPSCALER_SCALE"]);
            Assert.Equal(Path.Combine(_root, "runtime", "cache"), info.Environment["LARP_CACHE_DIR"]);
            Assert.Equal("off", info.Environment["LARP_FRAME_GENERATION"]);
            Assert.False(info.UseShellExecute);
        }
        Assert.Throws<ArgumentOutOfRangeException>(() => factory.CreateWarm(Settings, 0));
        Assert.Empty(Directory.GetFileSystemEntries(_root));
    }

    private static ProcessStartInfo Helper(string command) =>
        new(Path.Combine(Environment.SystemDirectory, "cmd.exe"))
        {
            UseShellExecute = false,
            ArgumentList = { "/d", "/c", command }
        };

    [Fact]
    public async Task CapturesBothStreamsAndExitCode()
    {
        var lines = new List<string>();
        var manager = new EngineProcessManager();
        var code = await manager.RunAsync(Helper("echo output&echo error 1>&2&exit /b 7"), lines.Add);
        Assert.Equal(7, code);
        Assert.Contains("output", lines);
        Assert.Contains(lines, line => line.Trim() == "error");
        Assert.False(manager.IsBusy);
    }

    [Fact]
    public async Task ExclusiveUntilCancelled()
    {
        var manager = new EngineProcessManager();
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        var running = manager.RunAsync(Helper("ping.exe -n 12 127.0.0.1"), _ => { }, stop.Token);
        try
        {
            Assert.True(manager.IsBusy);
            await Assert.ThrowsAsync<InvalidOperationException>(() => manager.RunAsync(Helper("exit")));
            await Assert.ThrowsAsync<InvalidOperationException>(() => new EngineProcessManager().RunAsync(Helper("exit")));
        }
        finally
        {
            stop.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => running);
        }
        Assert.False(manager.IsBusy);
    }

    private sealed class FakeHardware(bool fail = false) : IHardwareProbe
    {
        public Task<HardwareSnapshot> InspectAsync() => fail
            ? Task.FromException<HardwareSnapshot>(new IOException("Probe failed"))
            : Task.FromResult(new HardwareSnapshot("Test CPU", 32L << 30,
                [new("GPU A", 16L << 30, "1.2.3"), new("GPU B", null, null)]));
    }

    [Fact]
    public async Task OverviewShowsSeparateGpusAndMissingValues()
    {
        var store = new JsonSettingsService(FilePath);
        store.Save(Settings);
        var model = new MainViewModel(new FakeGame(), store, new InstallationProbe(),
            new WarmHistory(_root), new FakeHardware(), Saves, new GameGraphics(), Diagnostics, new EngineUpdates(), OfflineCatalog);
        await model.RefreshAsync();
        Assert.Equal(new[] { "Test CPU", "32 GiB", "GPU A", "16 GiB", "1.2.3", "GPU B", "Unavailable", "Unavailable" },
            model.HardwareRows.Select(x => x.Value));
    }

    [Fact]
    public async Task HardwareFailureDoesNotBlockLaunch()
    {
        var store = new JsonSettingsService(FilePath);
        store.Save(Settings);
        var model = new MainViewModel(new FakeGame(), store, new InstallationProbe(),
            new WarmHistory(_root), new FakeHardware(true), Saves, new GameGraphics(), Diagnostics, new EngineUpdates(), OfflineCatalog);
        await model.RefreshAsync();
        Assert.Contains("Probe failed", Assert.Single(model.HardwareRows).Value);
        Assert.True(model.PlayCommand.CanExecute(null));
    }

    private sealed class FakeGame(int lines = 0, int exitCode = 0) : IGameService
    {
        public bool IsInstalled(GameSettings settings) => true;
        public bool IsRunning => false;
        public Task<int> LaunchAsync(GameSettings settings) => throw new NotSupportedException();
        public Task<int> WarmAsync(GameSettings settings, int jobs, Action<string> output, CancellationToken token)
        {
            for (var i = 0; i < lines; i++) output($"line {i}");
            output("pipelines: 5/10");
            return Task.FromResult(exitCode);
        }
    }

    [Fact]
    public async Task FailedRunExportsOutputBeyondScreenLimit()
    {
        var store = new JsonSettingsService(FilePath);
        store.Save(Settings);
        var model = new MainViewModel(new FakeGame(3500, 7), store, new InstallationProbe(), new WarmHistory(_root), new FakeHardware(), Saves, new GameGraphics(), Diagnostics, new EngineUpdates(), OfflineCatalog);
        await model.RefreshAsync();
        await model.WarmCommand.ExecuteAsync(null);
        var run = Assert.Single(model.RecentRuns);
        Assert.Equal("Failed", run.Outcome);
        Assert.Equal(7, run.ExitCode);
        var export = Path.Combine(_root, "failure.log");
        await model.ExportLogAsync(run, export);
        var lines = File.ReadAllLines(export);
        Assert.Equal(3501, lines.Length);
        Assert.Equal("line 0", lines[0]);
        Assert.Equal("pipelines: 5/10", lines[^1]);
        Assert.True(model.PlayCommand.CanExecute(null));
    }

    [Fact]
    public async Task UnwritableHistoryDoesNotHideEngineResult()
    {
        var store = new JsonSettingsService(FilePath);
        store.Save(Settings);
        var model = new MainViewModel(new FakeGame(), store, new InstallationProbe(), new WarmHistory(FilePath), new FakeHardware(), Saves, new GameGraphics(), Diagnostics, new EngineUpdates(), OfflineCatalog);
        await model.RefreshAsync();
        await model.WarmCommand.ExecuteAsync(null);
        Assert.Contains("preparation completed", model.Status);
        Assert.Contains("Could not save history", model.Status);
        Assert.Empty(model.RecentRuns);
        Assert.Equal(Settings, store.Load());
    }

    [Fact]
    public async Task ReportsIsolatedCache()
    {
        var probe = new InstallationProbe();
        Directory.CreateDirectory(probe.CachePath(Settings));
        File.WriteAllBytes(Path.Combine(probe.CachePath(Settings), "sample"), new byte[1048576]);
        var report = await probe.InspectAsync(Settings);
        Assert.Contains($"{1:N1} MiB cached", report.Storage);
        Assert.Contains("Missing", report.Engine);
        Assert.StartsWith("RDNA Executable missing   •   ", report.Engine);
    }

    [Fact]
    public void PreservesCustomScale()
    {
        var store = new JsonSettingsService(FilePath);
        var settings = Settings;
        settings.UpscalerScale = 0.72;
        store.Save(settings);
        var model = new MainViewModel(new FakeGame(), store, new InstallationProbe(), new WarmHistory(_root), new FakeHardware(), Saves, new GameGraphics(), Diagnostics, new EngineUpdates(), OfflineCatalog);
        Assert.Equal("Custom", model.Quality);
        model.Quality = "Performance";
        model.SaveSettingsCommand.Execute(null);
        Assert.Equal(0.5, store.Load().UpscalerScale);
        model.Quality = "Custom";
        model.SaveSettingsCommand.Execute(null);
        Assert.Equal(0.72, store.Load().UpscalerScale);
    }

    [Fact]
    public void InvalidJsonDisablesOperations()
    {
        var store = new JsonSettingsService(FilePath);
        store.Save(Settings);
        File.WriteAllText(FilePath, "null");
        var model = new MainViewModel(new FakeGame(), store, new InstallationProbe(), new WarmHistory(_root), new FakeHardware(), Saves, new GameGraphics(), Diagnostics, new EngineUpdates(), OfflineCatalog);
        Assert.False(model.SaveSettingsCommand.CanExecute(null));
        Assert.False(model.PlayCommand.CanExecute(null));
        Assert.False(model.WarmCommand.CanExecute(null));
    }

    [Fact]
    public async Task SimulatedWarmDisplaysProgress()
    {
        var store = new JsonSettingsService(FilePath);
        store.Save(Settings);
        var model = new MainViewModel(new FakeGame(), store, new InstallationProbe(), new WarmHistory(_root), new FakeHardware(), Saves, new GameGraphics(), Diagnostics, new EngineUpdates(), OfflineCatalog);
        await model.RefreshAsync();
        await model.WarmCommand.ExecuteAsync(null);
        Assert.Equal(50, model.Percent);
        var record = Assert.Single(model.RecentRuns);
        Assert.Equal("Completed", record.Outcome);
        Assert.Equal(5, record.Progress?.Done);
        Assert.True(record.LogComplete);
        var path = Path.Combine(_root, "export.log");
        await model.ExportLogAsync(record, path);
        Assert.Contains("pipelines: 5/10", File.ReadAllText(path));
        var history = new WarmHistory(_root);
        await Assert.ThrowsAsync<IOException>(() => history.ExportAsync(record.Id, path));
        File.WriteAllText(Path.Combine(_root, $"{Guid.NewGuid():N}.json"), "{");
        var (runs, skipped) = await history.RecentAsync();
        Assert.Equal(1, skipped);
        Assert.Equal(record, Assert.Single(runs));
        Assert.Contains("5/10", model.Log);
        Assert.False(model.IsRunning);
    }

    [Fact]
    public async Task SavesOnlyValidatedPathsAndKeepsGraphicsDraftSeparate()
    {
        var store = new JsonSettingsService(FilePath);
        store.Save(Settings);
        var service = new RdnaGameService(new RdnaEnvironmentFactory(), new EngineProcessManager());
        var model = new MainViewModel(service, store, new InstallationProbe(), new WarmHistory(_root), new FakeHardware(), Saves, new GameGraphics(), Diagnostics, new EngineUpdates(), OfflineCatalog);
        model.Resolution = "1920x1080";
        model.EngineFolder = Path.Combine(_root, "another engine");
        var previousCache = model.CachePath;
        await model.SavePathsCommand.ExecuteAsync(null);
        Assert.Equal(Settings, store.Load());
        Assert.Equal(previousCache, model.CachePath);
        Assert.True(model.PathsChanged);
        Directory.CreateDirectory(Settings.GameDirectory);
        Directory.CreateDirectory(Path.Combine(model.EngineFolder, "bin"));
        File.WriteAllText(Path.Combine(Settings.GameDirectory, "game_scarlett_master.exe"), "");
        File.WriteAllText(Path.Combine(model.EngineFolder, "bin", "vodka.exe"), "");
        await model.SavePathsCommand.ExecuteAsync(null);
        Assert.Equal(model.EngineFolder, store.Load().EngineDirectory);
        Assert.Equal("3840x2160", store.Load().Resolution);
        Assert.Equal(Path.Combine(model.EngineFolder, "runtime", "cache"), model.CachePath);
        Assert.False(Directory.Exists(model.CachePath));
        Assert.True(model.PlayCommand.CanExecute(null));
        model.GameFolder = "relative";
        Assert.False(model.PlayCommand.CanExecute(null));
        Assert.False(model.WarmCommand.CanExecute(null));
        await model.SavePathsCommand.ExecuteAsync(null);
        Assert.Equal(Settings.GameDirectory, store.Load().GameDirectory);
        model.RestorePathsCommand.Execute(null);
        Assert.False(model.PathsChanged);
        Assert.True(model.PlayCommand.CanExecute(null));
    }

    [Fact]
    public async Task WindowBindsNavigationAndSave()
    {
        var result = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                var app = new System.Windows.Application();
                app.Resources = new ResourceDictionary
                {
                    Source = new Uri("/VictoryLauncher.Desktop;component/Theme.xaml", UriKind.Relative)
                };
                var store = new JsonSettingsService(FilePath);
                store.Save(Settings);
                var model = new MainViewModel(new FakeGame(), store, new InstallationProbe(), new WarmHistory(_root), new FakeHardware(), Saves, new GameGraphics(), Diagnostics, new EngineUpdates(), OfflineCatalog);
                model.UpdateSteps = [
                    new(1, "Installation check", "Completed"),
                    new(4, "Port build", "In progress", 67),
                    new(7, "Executable replacement", "Waiting"),
                    new(8, "Final integrity check", "Interrupted", 33)
                ];
                WriteSlot("WPF");
                WriteGraphics("[untested]\nlighting_quality = high");
                Saves.BackupAsync(Settings, "Test").GetAwaiter().GetResult();
                model.ReadGraphicsFileCommand.ExecuteAsync(null).GetAwaiter().GetResult();
                Assert.Single(model.Groups);
                model.RefreshAsync().GetAwaiter().GetResult();
                // The headless STA has no Application.Run loop to install the WPF context.
                // Post asynchronous command notifications back to this dispatcher.
                SynchronizationContext.SetSynchronizationContext(
                    new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
                var window = new MainWindow(model);
                var nav = (ListBox)window.FindName("Nav");
                var pages = (TabControl)window.FindName("Pages");
                var languages = (ComboBox)window.FindName("Languages");
                foreach (var index in new[] { 0, 3, 2, 1, 4, 5, 6, 7, 1 })
                {
                    nav.SelectedIndex = index;
                    window.Measure(new Size(1080, 770));
                    window.Arrange(new Rect(0, 0, 1080, 770));
                    window.Dispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
                    Assert.Equal(index, pages.SelectedIndex);
                    if (index == 4)
                    {
                        var wait = new DispatcherFrame();
                        model.ScanSavesCommand.ExecutionTask!.ContinueWith(_ =>
                            window.Dispatcher.BeginInvoke(() => wait.Continue = false), TaskScheduler.Default);
                        Dispatcher.PushFrame(wait);
                        Assert.Single(model.SaveBackups);
                    }
                    CheckLocalizedLayout(window, pages, nav, languages);
                    if (index == 0)
                    {
                        var shortcuts = VisualChildren<Button>((StackPanel)window.FindName("ActionPanel")).ToArray();
                        Assert.Equal(4, shortcuts.Length);
                        shortcuts[0].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                        Assert.Equal(2, nav.SelectedIndex);
                        nav.SelectedIndex = 0;
                        window.Dispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
                        var edit = (Button)window.FindName("EditGame");
                        edit.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                        window.Dispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
                        Assert.Equal(1, pages.SelectedIndex);
                        Assert.True(model.HasDocument);
                    }
                    if (index == 3)
                    {
                        Assert.Equal(6, model.ActiveFolders.Count());
                        Assert.True(model.PathsEditable);
                    }
                }
                var translations = new[] { "Graphics", "Gráficos", "Gráficos" };
                Assert.Equal(translations.Length, languages.Items.Count);
                model.FrameRate = 30;
                for (var i = 0; i < translations.Length; i++)
                {
                    languages.SelectedIndex = i;
                    window.Dispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
                    Assert.Equal(translations[i], ((ListBoxItem)nav.Items[1]).Content);
                    Assert.Equal(VictoryLauncher.Desktop.Localization.Languages[i].Tag, store.Load().Language);
                    Assert.Equal(60, store.Load().FrameRate);
                    Assert.Equal(30, model.FrameRate);
                }
                languages.SelectedIndex = 1;
                var root = (FrameworkElement)window.Content;
                root.Measure(new Size(1080, 720));
                root.Arrange(new Rect(0, 0, 1080, 720));
                root.UpdateLayout();
                var scroll = (ScrollViewer)pages.Template.FindName("PageScroll", pages);
                scroll.ScrollToTop();
                window.Dispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
                var wheel = new System.Windows.Input.MouseWheelEventArgs(System.Windows.Input.Mouse.PrimaryDevice, 0, -120)
                {
                    RoutedEvent = UIElement.PreviewMouseWheelEvent
                };
                scroll.RaiseEvent(wheel);
                window.Dispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
                root.UpdateLayout();
                Assert.True(wheel.Handled);
                Assert.True(scroll.VerticalOffset >= 120);
                Assert.Equal("Victory Launcher", window.Title);
                var toggle = (CheckBox)window.FindName("FrameGenerationSwitch");
                var track = (Border)toggle.Template.FindName("Track", toggle);
                var off = track.Background;
                toggle.IsChecked = true;
                Assert.NotEqual(off, track.Background);
                toggle.IsChecked = false;
                Assert.Equal(off, track.Background);
                var focus = toggle.Template.Triggers.OfType<Trigger>()
                    .Single(t => t.Property == UIElement.IsKeyboardFocusedProperty);
                Assert.DoesNotContain(focus.Setters.OfType<Setter>(), setter => setter.Property == Border.BackgroundProperty);
                var sizes = (ListBox)window.FindName("Sizes");
                Assert.Equal("3840x2160", sizes.SelectedItem);
                sizes.SelectedItem = "1920x1080";
                var save = (Button)window.FindName("Save");
                var buttonTriggers = save.Template.Triggers.OfType<Trigger>().ToArray();
                Assert.Contains(buttonTriggers, t => t.Property == UIElement.IsKeyboardFocusedProperty);
                Assert.Contains(buttonTriggers, t => t.Property == UIElement.IsEnabledProperty && Equals(t.Value, false));
                var navItem = (ListBoxItem)nav.SelectedItem;
                var selected = navItem.Template.Triggers.OfType<Trigger>().Single(t => t.Property == ListBoxItem.IsSelectedProperty);
                Assert.Contains(selected.Setters.OfType<Setter>(), s => s.Property == Border.BorderThicknessProperty);
                save.Command.Execute(null);
                Assert.Equal("1920x1080", store.Load().Resolution);
                window.Close();
                app.Shutdown();
                result.SetResult();
            }
            catch (Exception ex) { result.SetException(ex); }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        await result.Task.WaitAsync(TimeSpan.FromSeconds(45));
    }

    [Fact]
    public void TechnicalMessagesKeepNumbersAndUserNamesInEveryLanguage()
    {
        foreach (var language in Localization.Languages)
        {
            foreach (var message in new[] { "Preparation exited with code -37", "Game exited with code -37",
                "37 unreadable backups skipped.", "Imported 37 files into backup history. Active saves unchanged.",
                "Skipped 37 unreadable records.", "Checking SHA-256…", "Preparation stopped. Cache may be incomplete." })
            {
                var translated = Localization.Translate(message, language.Tag);
                if (language.Tag != "en-US") Assert.NotEqual(message, translated);
                if (message.Contains("37")) Assert.Contains(message.Contains("-37") ? "-37" : "37", translated);
            }
            Assert.EndsWith(" • Completed files", Localization.Translate("Restored • Completed files", language.Tag));
        }
    }

    private static void CheckLocalizedLayout(MainWindow window, TabControl pages, ListBox nav, ComboBox languages)
    {
        var root = (FrameworkElement)window.Content;
        foreach (var scale in new[] { 1.0, 1.25, 1.5, 2.0 })
        {
            VisualTreeHelper.SetRootDpi(root, new DpiScale(scale, scale));
            var size = new Size(Math.Min(1100, 1640 / scale), Math.Min(720, 920 / scale));
            for (int i = 0; i < languages.Items.Count; i++)
            {
                languages.SelectedIndex = i;
                window.Dispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
                root.Measure(size);
                root.Arrange(new Rect(size));
                root.UpdateLayout();
                var scroll = (ScrollViewer)pages.Template.FindName("PageScroll", pages);
                Assert.Equal(i, languages.SelectedIndex);
                Assert.Contains(VisualChildren<TextBlock>(languages),
                    label => label.Text == Localization.Languages[i].Name);
                Assert.Equal(scale, VisualTreeHelper.GetDpi(root).DpiScaleX, 2);
                Assert.Equal(scale, VisualTreeHelper.GetDpi(nav).DpiScaleX, 2);
                foreach (var label in VisualChildren<TextBlock>(nav))
                {
                    var pos = label.TransformToAncestor(nav).Transform(new Point());
                    Assert.True(pos.X >= -1 && pos.X + label.ActualWidth <= nav.ActualWidth + 1,
                        $"{window.Language} {label.Text} extends beyond navigation");
                }
                Assert.True(nav.ActualHeight > 0 && scroll.ViewportHeight > 80, $"page {pages.SelectedIndex} scale {scale} nav {nav.ActualHeight} viewport {scroll.ViewportHeight} root {root.RenderSize} pages {pages.RenderSize}");
                Assert.True(scroll.ExtentWidth <= scroll.ViewportWidth + 1);
                Assert.Equal(Localization.Translate("WORKSPACE", window.Language.IetfLanguageTag),
                    System.Windows.Automation.AutomationProperties.GetName(nav));
                Assert.Contains(languages.Template.Triggers.OfType<Trigger>(),
                    t => t.Property == UIElement.IsKeyboardFocusWithinProperty);
                foreach (var field in VisualChildren<Control>(scroll)
                    .Where(c => c is ComboBox or ListBox or TextBox or ProgressBar))
                    Assert.False(string.IsNullOrWhiteSpace(System.Windows.Automation.AutomationProperties.GetName(field)),
                        $"Missing accessible name on page {pages.SelectedIndex} for {field.GetType().Name}");
                var buttons = VisualChildren<Button>(scroll).Where(b => b.Visibility == Visibility.Visible).ToArray();
                Assert.NotEmpty(buttons);
                if (pages.SelectedIndex == 0)
                {
                    var panel = (StackPanel)window.FindName("ActionPanel");
                    var wide = size.Width >= 1080;
                    Assert.Equal(wide ? 1 : 0, Grid.GetColumn(panel));
                    Assert.Equal(wide ? 0 : 1, Grid.GetRow(panel));
                    var order = buttons.Where(b => b.IsTabStop).OrderBy(b => b.TabIndex).ToArray();
                    Assert.Equal(new[] { "PlayOverview", "EditGame", "RefreshOverview" }, order.Take(3).Select(b => b.Name));
                    var targets = new[] { 2, 4, 6, 7 };
                    Assert.Equal(7, order.Length);
                    for (var j = 0; j < targets.Length; j++)
                    {
                        var target = (ListBoxItem)nav.Items[targets[j]];
                        Assert.Same(target, order[j + 3].CommandParameter);
                        Assert.Equal(target.Content, order[j + 3].Content);
                        Assert.Equal(target.IsEnabled, order[j + 3].IsEnabled);
                    }
                }
                foreach (var button in buttons)
                {
                    var bounds = button.TransformToAncestor(scroll).TransformBounds(new Rect(button.RenderSize));
                    Assert.True(bounds.Left >= -1 && bounds.Right <= scroll.ViewportWidth + 1 && bounds.Width > 0,
                        $"{scale}x {window.Language} {pages.SelectedIndex} {button.Content} {bounds} / {scroll.ViewportWidth}");
                }
            }
        }
        languages.SelectedIndex = 0;
        VisualTreeHelper.SetRootDpi(root, new DpiScale(1, 1));
    }

    private static IEnumerable<T> VisualChildren<T>(DependencyObject parent) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T item) yield return item;
            foreach (var nested in VisualChildren<T>(child)) yield return nested;
        }
    }
}
