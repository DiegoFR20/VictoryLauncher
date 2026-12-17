using VictoryLauncher.Domain.Models;
using VictoryLauncher.Application.Interfaces;

namespace VictoryLauncher.Application;

public static class GraphicsSuggestion
{
    // Memory budget heuristic, not a measured game default.
    public static string Select(GameOption option, HardwareSnapshot? hardware)
    {
        var ram = hardware?.InstalledMemoryBytes ?? 0;
        var vram = hardware?.Adapters.Count == 1 ? hardware.Adapters[0].VideoMemoryBytes ?? 0 : 0;
        const long gib = 1L << 30;
        var high = ram >= 16 * gib && vram >= 8 * gib;
        var medium = ram >= 12 * gib && vram >= 4 * gib;
        if (option.Choices.Contains("on"))
            return option.Key == "motion_blur" || !medium || (option.Key == "shadow_long_shadows" && !high)
                ? "off" : "on";
        return high ? "high" : medium ? "medium" : "low";
    }
}
