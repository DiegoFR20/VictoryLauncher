using System.Diagnostics;
using System.Text.RegularExpressions;
using static VictoryLauncher.Infrastructure.Services.LocalPath;

namespace VictoryLauncher.Infrastructure.Services;

internal static class PortSource
{
    internal static string Normalize(string source)
    {
        source = source.Trim();
        if (source.Length == 0 || source.Any(char.IsControl)) throw new InvalidDataException("Invalid Git source.");
        if (Path.IsPathFullyQualified(source) && char.IsAsciiLetter(source[0]) && source[1] == ':')
        {
            var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(source));
            RejectLinks(root);
            var metadata = Path.Combine(root, ".git");
            RejectLinks(metadata);
            if (!Directory.Exists(metadata)) throw new InvalidDataException("Select a Git clone.");
            return root;
        }
        if (!Uri.TryCreate(source, UriKind.Absolute, out var url) || url.Scheme != "https" ||
            url.Host.Length == 0 || url.UserInfo != "" || url.Query != "" || url.Fragment != "" || url.AbsolutePath == "/" ||
            source.Contains('\\') || source.Contains('@') || !source.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Use an HTTPS Git URL without credentials or a local clone.");
        return url.AbsoluteUri;
    }

    internal static async Task<string> ResolveAsync(string source, CancellationToken token)
    {
        var origin = Normalize(source);
        var probe = Directory.CreateTempSubdirectory("VictoryGit-");
        string output;
        try { output = await RunAsync("git", probe.FullName, token, "ls-remote", "--exit-code", "--", origin, "HEAD"); }
        finally { probe.Delete(); }
        var parts = output.Trim().Split('\t');
        if (parts.Length != 2 || parts[1] != "HEAD" || !Regex.IsMatch(parts[0], @"\A[a-f0-9]{40}(?:[a-f0-9]{24})?\z"))
            throw new InvalidDataException("Invalid Git revision.");
        return parts[0];
    }

    internal static async Task CheckoutAsync(string source, string revision, string directory, CancellationToken token, Action<int>? report = null)
    {
        await RunAsync("git", directory, token, "init", "--quiet", "--template=");
        await RunAsync("git", directory, token, report, "fetch", "--progress", "--no-tags", "--depth=1", "--", Normalize(source), "HEAD");
        var fetched = await RunAsync("git", directory, token, "rev-parse", "--verify", "FETCH_HEAD^{commit}");
        if (fetched.Trim() != revision || !Regex.IsMatch(revision, @"\A[a-f0-9]{40}(?:[a-f0-9]{24})?\z"))
            throw new InvalidDataException("Source changed. Check the revision again.");
        await RunAsync("git", directory, token, "checkout", "--quiet", "--detach", revision);
    }

    internal static async Task BuildAsync(string directory, string output, CancellationToken token, Action<int> report)
    {
        RejectLinks(Path.Combine(directory, "Cargo.toml"));
        RejectLinks(Path.Combine(directory, "Cargo.lock"));
        await RunAsync("cargo", directory, token, report, "build", "--locked", "--release", "--bin", "vodka",
            "--target-dir", output);
    }

    private static Task<string> RunAsync(string tool, string directory, CancellationToken token, params string[] args) =>
        RunAsync(tool, directory, token, null, args);

    private static async Task<string> RunAsync(string tool, string directory, CancellationToken token, Action<int>? report, params string[] args)
    {
        token.ThrowIfCancellationRequested();
        var info = new ProcessStartInfo(tool)
        {
            WorkingDirectory = directory, UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true
        };
        if (tool == "git")
        {
            foreach (var key in info.Environment.Keys.Where(k => k.StartsWith("GIT_", StringComparison.OrdinalIgnoreCase)).ToArray())
                info.Environment.Remove(key);
            info.Environment["GIT_CEILING_DIRECTORIES"] = Path.GetDirectoryName(directory);
            if (report != null) info.Environment["LC_ALL"] = "C";
            info.Environment["GIT_CONFIG_NOSYSTEM"] = "1";
            info.Environment["GIT_CONFIG_GLOBAL"] = "NUL";
            info.Environment["GIT_TERMINAL_PROMPT"] = "0";
            info.Environment["GIT_ALLOW_PROTOCOL"] = "https:file";
            foreach (var option in new[] { "core.hooksPath=NUL", "core.symlinks=false", "core.autocrlf=false",
                "http.sslVerify=true", "http.followRedirects=false", "fetch.fsckObjects=true", "submodule.recurse=false" })
            {
                info.ArgumentList.Add("-c");
                info.ArgumentList.Add(option);
            }
        }
        else
        {
            info.Environment["CARGO_TERM_PROGRESS_WHEN"] = "always";
            info.Environment["CARGO_TERM_PROGRESS_WIDTH"] = "120";
            info.Environment["CARGO_TERM_COLOR"] = "never";
            info.Environment["RUSTFLAGS"] = "-C target-cpu=x86-64-v3";
            info.Environment.Remove("CARGO_ENCODED_RUSTFLAGS");
        }
        foreach (var arg in args) info.ArgumentList.Add(arg);
        using var process = Process.Start(info) ?? throw new IOException("Could not start " + tool);
        process.StandardInput.Close();
        var stdout = DrainAsync(process.StandardOutput);
        var stderr = DrainAsync(process.StandardError, report, tool == "cargo");
        try
        {
            await process.WaitForExitAsync(token);
            await Task.WhenAll(stdout, stderr).WaitAsync(token);
        }
        catch (OperationCanceledException)
        {
            try { process.Kill(entireProcessTree: true); }
            catch (InvalidOperationException) { }
            await process.WaitForExitAsync();
            throw;
        }
        if (process.ExitCode != 0)
            throw new IOException($"{tool} exited with code {process.ExitCode}. {stderr.Result.Trim()}");
        return stdout.Result;
    }

    internal static async Task<string> DrainAsync(TextReader reader, Action<int>? report = null, bool cargo = false)
    {
        var last = -1;
        var tail = new System.Text.StringBuilder();
        var buffer = new char[4096];
        int n;
        while ((n = await reader.ReadAsync(buffer)) > 0)
        {
            tail.Append(buffer, 0, n);
            if (report != null)
            {
                // Both tools redraw lines with CR. Require a delimiter after the total across reads.
                var pattern = cargo
                    ? @"(?:^|[\r\n])[ \t]*Building\s+\[[=> ]*\]\s+([0-9]{1,8})/([0-9]{1,8})(?=[:\s])"
                    : @"(?:^|[\r\n])Receiving objects:\s*([0-9]{1,3})%";
                foreach (Match match in Regex.Matches(tail.ToString(), pattern))
                {
                    var percent = int.Parse(match.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
                    if (cargo)
                    {
                        var total = int.Parse(match.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture);
                        if (total == 0 || percent > total) continue;
                        percent = (int)(100L * percent / total);
                    }
                    if (percent <= last || percent > 100) continue;
                    last = percent;
                    report(percent);
                }
            }
            if (tail.Length > 4096) tail.Remove(0, tail.Length - 4096);
        }
        return tail.ToString();
    }
}
