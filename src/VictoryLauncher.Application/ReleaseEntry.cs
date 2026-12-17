using System.Text.RegularExpressions;
using VictoryLauncher.Application.Interfaces;

namespace VictoryLauncher.Application;

public sealed record ReleaseEntry(string Tag, Version Number, DateTimeOffset? Published, string Notes, EngineRelease? Package)
{
    public string Name => Published is { } date ? $"{Tag}   ·   {date:yyyy-MM-dd}" : Tag;

    public static Version? ParseNumber(string? value)
    {
        var raw = value?.Trim();
        if (raw is ['v' or 'V', ..]) raw = raw[1..];
        if (raw == null || !Regex.IsMatch(raw, @"\A[0-9]+\.[0-9]+\.[0-9]+(?:\.[0-9]+)?\z") ||
            !Version.TryParse(raw, out var number)) return null;
        return new Version(number.Major, number.Minor, number.Build, Math.Max(number.Revision, 0));
    }
}
