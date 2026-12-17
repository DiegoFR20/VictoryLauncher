using System.Text.RegularExpressions;

namespace VictoryLauncher.Application;

public static class DiagnosticText
{
    private static readonly Regex Marker = new(
        @"(?:^|[\s\[\(\|:])(?<level>error|fatal|exception|failed|failure|warn(?:ing)?|info|debug|trace)(?:$|[\s\]\)\|:])",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    private static readonly Regex WindowsPath = new(
        """(?:[a-zA-Z]:[\\/]|\\\\)[^"'\r\n]*""", RegexOptions.NonBacktracking);

    public static string HidePaths(string text) => WindowsPath.Replace(text, "[path hidden]");

    public static string Level(string line) => Marker.Match(line).Groups["level"].Value.ToLowerInvariant() switch
    {
        "error" or "fatal" or "failed" or "failure" or "exception" => "Error",
        "warn" or "warning" => "Warning",
        "info" => "Info",
        "debug" or "trace" => "Debug",
        _ => "Other"
    };
}
