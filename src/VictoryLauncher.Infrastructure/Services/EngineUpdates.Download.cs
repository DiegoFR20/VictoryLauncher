using System.Net;
using VictoryLauncher.Application.Interfaces;
using VictoryLauncher.Domain.Models;

namespace VictoryLauncher.Infrastructure.Services;

public sealed partial class EngineUpdates
{
    private static readonly HttpClient Assets = new(new HttpClientHandler
    {
        AllowAutoRedirect = false, UseCookies = false
    });

    public Task<PackageInspection> DownloadAndInspectAsync(GameSettings settings, EngineRelease release,
        CancellationToken token, IProgress<long>? progress = null) => DownloadAndInspectAsync(settings, release, Assets, Path.GetTempPath(), token, progress);

    internal async Task<PackageInspection> DownloadAndInspectAsync(GameSettings settings, EngineRelease release,
        HttpClient client, string temp, CancellationToken token, IProgress<long>? progress = null)
    {
        settings.Validate();
        ReleaseCatalog.Validate(release);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromMinutes(5));
        var ct = timeout.Token;
        using var first = await client.GetAsync(release.Asset, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        var address = release.Asset;
        if (first.StatusCode == HttpStatusCode.Found)
        {
            address = first.Headers.Location;
            if (address is not { IsAbsoluteUri: true, Scheme: "https", Host: "release-assets.githubusercontent.com",
                IsDefaultPort: true, UserInfo: "", Fragment: "" })
                throw new InvalidDataException("Unexpected download location.");
        }
        using var redirected = address == release.Asset ? null :
            await client.GetAsync(address, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        var response = redirected ?? first;
        if (response.StatusCode != HttpStatusCode.OK || response.RequestMessage?.RequestUri != address ||
            response.Content.Headers.ContentLength is long size && size != release.Length)
            throw new InvalidDataException("Unexpected release response.");

        await using var source = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        await using var file = new FileStream(Path.Combine(temp, Path.GetRandomFileName()), FileMode.CreateNew,
            FileAccess.ReadWrite, FileShare.None, 81920, FileOptions.Asynchronous | FileOptions.DeleteOnClose);
        var buffer = new byte[81920];
        var timer = System.Diagnostics.Stopwatch.StartNew();
        while (file.Position < release.Length)
        {
            var count = await source.ReadAsync(buffer.AsMemory(0, (int)Math.Min(buffer.Length, release.Length - file.Position)), ct).ConfigureAwait(false);
            if (count == 0) throw new InvalidDataException("Truncated download.");
            await file.WriteAsync(buffer.AsMemory(0, count), ct).ConfigureAwait(false);
            if (timer.ElapsedMilliseconds >= 150 || file.Position == release.Length)
            {
                progress?.Report(file.Position);
                timer.Restart();
            }
        }
        if (await source.ReadAsync(buffer.AsMemory(0, 1), ct).ConfigureAwait(false) != 0)
            throw new InvalidDataException("Oversized download.");
        file.Position = 0;
        return await InspectStreamAsync(settings, release, file, ct).ConfigureAwait(false);
    }
}
