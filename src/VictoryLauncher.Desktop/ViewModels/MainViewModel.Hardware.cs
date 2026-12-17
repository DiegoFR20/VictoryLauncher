using CommunityToolkit.Mvvm.ComponentModel;
using VictoryLauncher.Application.Interfaces;

namespace VictoryLauncher.Desktop.ViewModels;

public partial class MainViewModel
{
    private readonly IHardwareProbe _hardware;
    public sealed record HardwareRow(string Label, string Value);

    [ObservableProperty] private HardwareRow[] hardwareRows = [new("CPU", "Detecting hardware…")];

    private static string Memory(long? bytes) =>
        bytes is > 0 ? $"{bytes.Value / 1073741824d:0.##} GiB" : "Unavailable";

    private async Task RefreshHardwareAsync()
    {
        try
        {
            var snapshot = await _hardware.InspectAsync();
            var rows = new List<HardwareRow>
            {
                new("CPU", string.IsNullOrWhiteSpace(snapshot.Processor) ? "Unavailable" : snapshot.Processor),
                new("RAM", Memory(snapshot.InstalledMemoryBytes))
            };
            if (snapshot.Adapters.Count == 0) rows.Add(new("GPU", "Unavailable"));
            foreach (var gpu in snapshot.Adapters)
            {
                rows.Add(new("GPU", gpu.Name));
                rows.Add(new("VRAM", Memory(gpu.VideoMemoryBytes)));
                rows.Add(new("Driver", string.IsNullOrWhiteSpace(gpu.DriverVersion) ? "Unavailable" : gpu.DriverVersion));
            }
            HardwareRows = rows.ToArray();
        }
        catch (Exception ex)
        {
            HardwareRows = [new("System", "Hardware scan unavailable: " + ex.Message)];
        }
    }
}
