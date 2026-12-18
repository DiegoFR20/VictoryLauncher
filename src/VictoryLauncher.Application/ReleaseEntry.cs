using System.Text.RegularExpressions;
using VictoryLauncher.Application.Interfaces;

namespace VictoryLauncher.Application;

public sealed record ReleaseEntry(string Tag, Version Number, DateTimeOffset? Published, string Notes, EngineRelease? Package)
{
    public string Name => Published is { } date ? $"{Tag}   ·   {date:yyyy-MM-dd}" : Tag;

    public static string? VersionLabel(string? value)
    {
        var label = value?.Trim();
        if (label is not { Length: > 0 and <= 128 } ||
            !Regex.IsMatch(label, @"\A[vV]?\d+\.\d+\.\d+(?:\.\d+)?(?:-[a-zA-Z0-9-]+(?:\.[a-zA-Z0-9-]+)*)?(?:\+[a-zA-Z0-9-]+(?:\.[a-zA-Z0-9-]+)*)?\z",
                RegexOptions.NonBacktracking)) return null;
        return ParseNumber(label.Split('-', '+')[0]) is { } number && number != new Version(0, 0, 0, 0) ? label : null;
    }

    public static Version? ParseNumber(string? value)
    {
        var raw = value?.Trim();
        if (raw is ['v' or 'V', ..]) raw = raw[1..];
        if (raw == null || !Regex.IsMatch(raw, @"\A[0-9]+\.[0-9]+\.[0-9]+(?:\.[0-9]+)?\z") ||
            !Version.TryParse(raw, out var number)) return null;
        return new Version(number.Major, number.Minor, number.Build, Math.Max(number.Revision, 0));
    }
}
