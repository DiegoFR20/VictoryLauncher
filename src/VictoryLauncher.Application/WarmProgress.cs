using System.Text.RegularExpressions;

namespace VictoryLauncher.Application;

public readonly record struct WarmProgress(long Done, long Total)
{
    public double Percent => 100d * Done / Total;

    public static WarmProgress? Parse(string line)
    {
        var match = Regex.Match(line, @"\APROGRESS[ \t]+(\d+)/(\d+)[ \t]*\z", RegexOptions.NonBacktracking);
        if (!match.Success)
            match = Regex.Match(line, @"\bpipelines?\s*(?:processed|compiled)?\s*[:=]?\s*(\d+)\s*/\s*(\d+)(?:\s|$)",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
        return match.Success && long.TryParse(match.Groups[1].Value, out var done)
            && long.TryParse(match.Groups[2].Value, out var total) && total > 0 && done <= total
            ? new(done, total) : null;
    }
}
