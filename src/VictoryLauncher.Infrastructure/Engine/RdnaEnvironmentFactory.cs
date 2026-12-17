using System.Diagnostics;
using System.Globalization;
using VictoryLauncher.Domain.Models;

namespace VictoryLauncher.Infrastructure.Engine;

public sealed class RdnaEnvironmentFactory
{
    public ProcessStartInfo Create(GameSettings settings)
    {
        settings.Validate();
        var engine = settings.EngineDirectory;
        var bin = Path.Combine(engine, "bin");
        var runtime = Path.Combine(engine, "runtime");
        var temp = Path.Combine(engine, "temp");
        var logs = Path.Combine(runtime, "logs");

        var startInfo = new ProcessStartInfo
        {
            FileName = Path.Combine(bin, "vodka.exe"),
            WorkingDirectory = bin,
            UseShellExecute = false
        };

        var env = startInfo.Environment;

        foreach (var key in env.Keys.ToArray())
        {
            if (key.StartsWith(
                    "LARP_", StringComparison.OrdinalIgnoreCase)
                || key.StartsWith(
                    "BOGDY_", StringComparison.OrdinalIgnoreCase))
            {
                env.Remove(key);
            }
        }

        env["TEMP"] = temp;
        env["TMP"] = temp;

        env["LARP_GAME_DIR"] = settings.GameDirectory;
        env["LARP_DATA_DIR"] = Path.Combine(runtime, "data");
        env["LARP_CACHE_DIR"] = Path.Combine(runtime, "cache");
        env["LARP_LOG_FILE"] = Path.Combine(logs, "startup.log");
        env["LARP_FSR_PATH"] = Path.Combine(bin, "fsr");

        env["LARP_RESOLUTION"] = settings.Resolution;

        env["LARP_FRAME_RATE"] = settings.FrameRate
            .ToString(CultureInfo.InvariantCulture);

        env["LARP_UPSCALER"] = settings.Upscaler;

        env["LARP_UPSCALER_SCALE"] = settings.UpscalerScale
            .ToString(CultureInfo.InvariantCulture);

        env["LARP_FRAME_GENERATION"] =
            settings.FrameGeneration ? "on" : "off";

        return startInfo;
    }

    public ProcessStartInfo CreateLaunch(GameSettings settings)
    {
        var info = Create(settings);
        info.ArgumentList.Add("run");
        info.ArgumentList.Add(Path.Combine(settings.GameDirectory, "game_scarlett_master.exe"));
        info.ArgumentList.Add("--execute");
        info.ArgumentList.Add("--console");
        info.ArgumentList.Add("series-x");
        return info;
    }

    public ProcessStartInfo CreateWarm(GameSettings settings, int jobs)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(jobs, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(jobs, 8);
        var info = Create(settings);
        info.ArgumentList.Add("prepare-shaders");
        info.ArgumentList.Add("--pipelines");
        info.ArgumentList.Add("--jobs");
        info.ArgumentList.Add(jobs.ToString(CultureInfo.InvariantCulture));
        info.ArgumentList.Add(settings.GameDirectory);
        return info;
    }
}
