using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VictoryLauncher.Application.Interfaces;
using VictoryLauncher.Application;
using VictoryLauncher.Domain.Models;

namespace VictoryLauncher.Desktop.ViewModels;

public partial class MainViewModel
{
    private readonly IGameGraphics _gameGraphics;
    private GraphicsDocument? _document;
    [ObservableProperty] private OptionGroup[] groups = [];
    [ObservableProperty] private string graphicsInfo = "Load the installed RDNA settings to edit game effects.";
    [ObservableProperty] private bool editingIni;

    public sealed partial class Choice(GameOption option, string recommendation) : ObservableObject
    {
        public GameOption Option { get; } = option;
        [ObservableProperty, NotifyPropertyChangedFor(nameof(DefaultHint))] private string selected = option.Value == "default" ? recommendation : option.Value;
        public string[] Values { get; } = option.Choices.Where(v => v != "default").ToArray();
        public string Recommendation { get; } = recommendation;
        public string DefaultHint => Selected == Option.Value ? "Saved in INI" :
            Selected == Recommendation ? "Suggested for this PC" : "Custom draft";
    }

    public sealed record OptionGroup(string Title, Choice[] Items);

    private void ClearDocument()
    {
        _document = null;
        Groups = [];
        GraphicsInfo = "Load the installed RDNA settings to edit game effects.";
        OnPropertyChanged(nameof(HasDocument));
    }

    public bool HasDocument => _document != null;

    public Dictionary<string, string> Changes() => Groups.SelectMany(g => g.Items)
        .Where(item => item.Selected != item.Option.Value)
        .ToDictionary(item => item.Option.Key, item => item.Selected);

    [RelayCommand]
    private void GameDefaults()
    {
        foreach (var item in Groups.SelectMany(g => g.Items)) item.Selected = item.Recommendation;
    }

    [RelayCommand]
    private Task ReadGraphicsFileAsync() => EditGraphicsAsync(false);

    public Task ApplyGraphicsFileAsync() => EditGraphicsAsync(true);

    private async Task EditGraphicsAsync(bool apply)
    {
        if (!CanManageFiles || (apply && _document == null)) return;
        EditingIni = IsRunning = true;
        UpdateCommands();
        try
        {
            if (apply)
            {
                var backup = await _gameGraphics.ApplyAsync(_settings, _document!.Revision, Changes());
                Status = "Applied. Previous settings saved as " + System.IO.Path.GetFileName(backup);
                ClearDocument();
            }
            var loaded = await _gameGraphics.LoadAsync(_settings);
            _document = loaded;
            HardwareSnapshot? hardware = null;
            try { hardware = await _hardware.InspectAsync(); }
            catch (Exception ex) { RecordEvent(ex.Message); }
            Groups = loaded.Options.GroupBy(o => o.Group)
                .Select(g => new OptionGroup(g.Key, g.Select(o => new Choice(o, GraphicsSuggestion.Select(o, hardware))).ToArray())).ToArray();
            GraphicsInfo = loaded.Path;
            OnPropertyChanged(nameof(HasDocument));
            if (!apply) Status = "Game settings loaded.";
        }
        catch (Exception ex) { Status = ex.Message; }
        finally
        {
            EditingIni = IsRunning = false;
            UpdateCommands();
        }
    }
}
