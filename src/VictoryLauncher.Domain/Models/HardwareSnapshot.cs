namespace VictoryLauncher.Domain.Models;

public sealed record GraphicsAdapter(string Name, long? VideoMemoryBytes, string? DriverVersion);

public sealed record HardwareSnapshot(
    string? Processor, long? InstalledMemoryBytes, IReadOnlyList<GraphicsAdapter> Adapters);
