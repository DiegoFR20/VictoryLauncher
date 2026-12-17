namespace VictoryLauncher.Domain.Models;

public sealed record ManualDisplay(string Resolution, int Limit, double Scale, bool FrameGeneration);

public sealed record GameSettings
{
    public const string DefaultLanguage = "en-US";
    public static string SupportedLanguage(string? tag) => tag?.ToLowerInvariant() switch
    {
        "pt-br" => "pt-BR",
        "es-es" => "es-ES",
        _ => DefaultLanguage
    };

    public string Language { get; set; } = DefaultLanguage;
    public string PortSource { get; set; } = "";
    public ManualDisplay? PreviousDisplay { get; set; }
    public int BackupRetention { get; set; }

    public string GameDirectory { get; set; } =
        Path.Combine(AppContext.BaseDirectory, "game");

    public string EngineDirectory { get; set; } =
        Path.Combine(AppContext.BaseDirectory, "engine");

    public string Resolution { get; set; } = "3840x2160";

    public int FrameRate { get; set; } = 60;

    public string Upscaler { get; set; } = "fsr";

    public double UpscalerScale { get; set; } = 2.0 / 3.0;

    public bool FrameGeneration { get; set; } = false;

    public void Validate()
    {
        if (BackupRetention is not (0 or 5 or 10 or 20 or 50))
            throw new InvalidDataException("Unsupported backup retention target.");

        if (string.IsNullOrWhiteSpace(GameDirectory) || !Path.IsPathFullyQualified(GameDirectory)
            || string.IsNullOrWhiteSpace(EngineDirectory) || !Path.IsPathFullyQualified(EngineDirectory))
            throw new InvalidDataException("Game and engine paths must be absolute.");

        if (PreviousDisplay is { } old)
            (this with { Resolution = old.Resolution, FrameRate = old.Limit, UpscalerScale = old.Scale,
                FrameGeneration = old.FrameGeneration, PreviousDisplay = null }).Validate();

        if (Resolution is not ("1920x1080" or "2560x1440" or "3840x2160")
            || FrameRate is not (30 or 60) || Upscaler != "fsr"
            || !double.IsFinite(UpscalerScale) || UpscalerScale is < 0.5 or > 1)
            throw new InvalidDataException("Unsupported graphics configuration.");
    }
}
