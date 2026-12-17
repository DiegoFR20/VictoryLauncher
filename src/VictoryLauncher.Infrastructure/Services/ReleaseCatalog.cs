using System.Text.Json;
using System.Text.RegularExpressions;
using VictoryLauncher.Application;
using VictoryLauncher.Application.Interfaces;

namespace VictoryLauncher.Infrastructure.Services;

public sealed class ReleaseCatalog(HttpClient client) : IReleaseCatalog
{
    private const string Repo = "VGLALALA/vodka-rdna";
    private const string Zip = "vodka-rdna-win64.zip";

    private async Task<JsonDocument> RequestAsync(string endpoint, CancellationToken token)
    {
        var uri = new Uri($"https://api.github.com/repos/{Repo}/releases{endpoint}");
        using var request = new HttpRequestMessage(HttpMethod.Get, uri);
        request.Headers.UserAgent.ParseAdd("VictoryLauncher/1.0");
        using var response = await client.SendAsync(request, token);
        response.EnsureSuccessStatusCode();
        if (response.RequestMessage?.RequestUri != uri)
            throw new InvalidDataException("Unexpected release source.");
        return await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(token), cancellationToken: token);
    }

    public async Task<EngineRelease> LatestAsync(CancellationToken token)
    {
        using var document = await RequestAsync("/latest", token);
        return ParsePackage(document.RootElement);
    }

    public async Task<ReleaseEntry[]> HistoryAsync(CancellationToken token)
    {
        using var document = await RequestAsync("?per_page=30", token);
        var results = new List<ReleaseEntry>();
        foreach (var row in document.RootElement.EnumerateArray())
        {
            token.ThrowIfCancellationRequested();
            if (row.ValueKind != JsonValueKind.Object ||
                !row.TryGetProperty("draft", out var draft) || draft.ValueKind != JsonValueKind.False ||
                !row.TryGetProperty("prerelease", out var preview) || preview.ValueKind != JsonValueKind.False ||
                !row.TryGetProperty("tag_name", out var tag) || tag.ValueKind != JsonValueKind.String ||
                ReleaseEntry.ParseNumber(tag.GetString()) is not { } version) continue;
            var notes = row.TryGetProperty("body", out var body) && body.ValueKind == JsonValueKind.String
                ? body.GetString()! : "";
            DateTimeOffset? published = row.TryGetProperty("published_at", out var date) &&
                date.ValueKind == JsonValueKind.String && date.TryGetDateTimeOffset(out var instant) ? instant : null;
            EngineRelease? package = null;
            try { package = ParsePackage(row); }
            catch (Exception ex) when (ex is InvalidDataException or InvalidOperationException or
                KeyNotFoundException or FormatException or ArgumentException)
            {
                // Notes remain readable. A missing or inconsistent asset cannot be used for ZIP verification.
            }
            results.Add(new ReleaseEntry(tag.GetString()!, version, published, notes, package));
        }
        return results.OrderByDescending(x => x.Number).ThenByDescending(x => x.Published).DistinctBy(x => x.Number).ToArray();
    }

    private static EngineRelease ParsePackage(JsonElement root)
    {
        if (root.GetProperty("draft").GetBoolean() || root.GetProperty("prerelease").GetBoolean())
            throw new InvalidDataException("Expected a stable release.");
        var tag = root.GetProperty("tag_name").GetString()!;
        var notes = root.GetProperty("body").GetString() ?? "";
        var asset = root.GetProperty("assets").EnumerateArray()
            .Single(x => x.GetProperty("name").GetString() == Zip);
        var digest = asset.TryGetProperty("digest", out var value) ? value.GetString() : null;
        var match = Regex.Match(notes, @"(?i)SHA-256\s*\(\s*[\x60]?vodka-rdna-win64\.zip[\x60]?\s*\)\s*:\s*[\x60]?([a-f0-9]{64})\b",
            RegexOptions.NonBacktracking);
        var hash = match.Groups[1].Value;
        if (!string.IsNullOrEmpty(digest))
        {
            if (!digest.StartsWith("sha256:", StringComparison.Ordinal) ||
                (match.Success && !digest[7..].Equals(hash, StringComparison.OrdinalIgnoreCase)))
                throw new InvalidDataException("Release checksums disagree.");
            hash = digest[7..];
        }
        var release = new EngineRelease(tag, notes, new Uri(asset.GetProperty("browser_download_url").GetString()!),
            hash.ToUpperInvariant(), asset.GetProperty("size").GetInt64());
        Validate(release);
        return release;
    }

    internal static void Validate(EngineRelease release)
    {
        if (!Regex.IsMatch(release.Tag, @"\Av?\d+\.\d+\.\d+(?:\.\d+)?\z", RegexOptions.CultureInvariant)
            || release.Asset.OriginalString != $"https://github.com/{Repo}/releases/download/{release.Tag}/{Zip}"
            || release.Length is <= 0 or > 1073741824 || !Regex.IsMatch(release.Sha256, @"\A[A-Fa-f0-9]{64}\z"))
            throw new InvalidDataException("Unsupported release, asset URL, size or SHA-256.");
    }
}
