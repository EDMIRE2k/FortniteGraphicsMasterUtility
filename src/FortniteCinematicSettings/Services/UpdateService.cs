using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace FortniteCinematicSettings.Services;

internal sealed record UpdatePackage(Version Version, bool Installed, Uri Url, long Size, string Sha256);

internal sealed class UpdateService
{
    internal const string ReleasesPage = "https://github.com/EDMIRE2k/FortniteGraphicsMasterUtility/releases";
    // Use the repository ID as well as the public URL to avoid following a reused repository name.
    internal const string LatestRelease = "https://api.github.com/repositories/1262513529/releases/latest";
    internal static readonly Version CurrentVersion = new(typeof(UpdateService).Assembly.GetName().Version!.ToString(3));
    private static readonly HttpClient Client = new(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false });
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };
    private readonly HttpClient _http;

    internal UpdateService(HttpClient? http = null) => _http = http ?? Client;

    private sealed record Release(string? TagName, string? HtmlUrl, [property: JsonRequired] bool Draft,
        [property: JsonRequired] bool Prerelease, Asset[]? Assets);
    private sealed record Asset(string? Name, string? State, string? BrowserDownloadUrl, long Size, string? Digest);

    internal async Task<UpdatePackage?> CheckAsync(Version current, bool installed, CancellationToken token)
    {
        using var response = await GetAsync(new Uri(LatestRelease), "application/vnd.github+json", token).ConfigureAwait(false);
        if (response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests)
            throw new InvalidDataException("GitHub limited update checks. Try again later.");
        if (response.StatusCode == HttpStatusCode.NotFound)
            throw new InvalidDataException("No public release found. Try again later.");
        response.EnsureSuccessStatusCode();
        await response.Content.LoadIntoBufferAsync(1024 * 1024, token).ConfigureAwait(false);
        var json = await response.Content.ReadAsByteArrayAsync(token).ConfigureAwait(false);
        var release = JsonSerializer.Deserialize<Release>(json, JsonOptions);
        if (release is null || string.IsNullOrEmpty(release.TagName) || release.Draft || release.Prerelease)
            throw new InvalidDataException("GitHub did not return a stable release.");
        var tag = release.TagName;
        var number = tag.StartsWith('v') ? tag[1..] : tag;
        if (!Version.TryParse(number, out var version) || version.Build < 0 || version.Revision >= 0 ||
            version.ToString(3) != number || release.HtmlUrl != $"{ReleasesPage}/tag/{tag}")
            throw new InvalidDataException("The GitHub release name or address could not be verified.");
        if (version <= current) return null;

        string name = installed ? "FortniteGraphicsMasterUtility-SETUP.exe" : "FortniteGraphicsMasterUtility-STANDALONE.exe";
        string url = $"{ReleasesPage}/download/{tag}/{name}";
        var matches = release.Assets?.Where(a => a?.Name == name).ToArray();
        if (matches is not [{ State: "uploaded" } asset] || asset.BrowserDownloadUrl != url ||
            asset.Size is <= 0 or > 200 * 1024 * 1024 || asset.Digest is not { Length: 71 } digest ||
            !digest.StartsWith("sha256:", StringComparison.Ordinal) || !digest[7..].All(Uri.IsHexDigit))
            throw new InvalidDataException($"Version {version} has no verifiable {(installed ? "installer" : "standalone app")}. See GitHub releases.");
        return new(version, installed, new Uri(url), asset.Size, digest[7..]);
    }

    private async Task<HttpResponseMessage> GetAsync(Uri url, string accept, CancellationToken token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.UserAgent.ParseAdd($"FortniteGraphicsMasterUtility/{CurrentVersion}");
        request.Headers.Accept.ParseAdd(accept);
        return await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
    }

    private async Task<HttpResponseMessage> OpenAssetAsync(Uri url, CancellationToken token)
    {
        for (int redirect = 0; redirect <= 3; redirect++)
        {
            var response = await GetAsync(url, "application/octet-stream", token).ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.OK) return response;
            var location = response.Headers.Location;
            int status = (int)response.StatusCode;
            response.Dispose();
            if (status is < 300 or >= 400 || location is not { IsAbsoluteUri: true, Scheme: "https", IsDefaultPort: true } ||
                location.UserInfo.Length != 0 || location.Host is not ("release-assets.githubusercontent.com" or "objects.githubusercontent.com"))
                throw new InvalidDataException("GitHub could not provide a trusted download. Try again later.");
            url = location;
        }
        throw new InvalidDataException("Too many redirects from GitHub.");
    }

    internal async Task DownloadAsync(UpdatePackage package, string path, IProgress<int>? progress, CancellationToken token)
    {
        using var response = await OpenAssetAsync(package.Url, token).ConfigureAwait(false);
        if (response.Content.Headers.ContentLength is long length && length != package.Size)
            throw new InvalidDataException("The download size does not match the release.");
        await using var source = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
        var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536, useAsync: true);
        try
        {
            await using (file)
            {
                var buffer = new byte[65536];
                long total = 0;
                int last = -1;
                int count;
                while ((count = await source.ReadAsync(buffer, token).ConfigureAwait(false)) != 0)
                {
                    total += count;
                    if (total > package.Size) throw new InvalidDataException("Download exceeded the expected size.");
                    await file.WriteAsync(buffer.AsMemory(0, count), token).ConfigureAwait(false);
                    int percent = (int)(100 * total / package.Size);
                    if (percent != last)
                    {
                        last = percent;
                        progress?.Report(percent);
                    }
                }
                if (total != package.Size) throw new InvalidDataException("Download incomplete. Try again.");
            }
            await using var saved = File.OpenRead(path);
            byte[] hash = await SHA256.HashDataAsync(saved, token).ConfigureAwait(false);
            if (!Convert.ToHexString(hash).Equals(package.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("SHA-256 verification failed. The download was discarded.");
        }
        catch
        {
            try { File.Delete(path); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            throw;
        }
    }
}
