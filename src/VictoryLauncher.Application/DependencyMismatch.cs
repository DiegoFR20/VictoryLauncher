namespace VictoryLauncher.Application;

public sealed class DependencyMismatch(string file, string actual, params string[] expected)
    : IOException($"SHA-256 · {file}\n{actual}")
{
    public string FileName { get; } = file;
    public string Actual { get; } = actual;
    public string[] Expected { get; } = expected;
}
