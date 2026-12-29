using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using FortniteCinematicSettings.Services;

internal static partial class Program
{
    private sealed class TestHandler(Func<HttpRequestMessage, HttpResponseMessage> action) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            return Task.FromResult(action(request));
        }
    }

    private sealed class CancelOnProgress(CancellationTokenSource source) : IProgress<int>
    {
        public void Report(int percent)
        {
            Check(percent is > 0 and < 100, "Download reports partial progress");
            source.Cancel();
        }
    }

    private static HttpResponseMessage TestRelease(string tag, byte[] data, bool installed = false,
        bool draft = false, bool preview = false, bool foreign = false, string? digest = null)
    {
        string name = "FortniteGraphicsMasterUtility-" + (installed ? "SETUP" : "STANDALONE") + ".exe";
        string url = foreign ? "https://example.org/" : $"{UpdateService.ReleasesPage}/download/{tag}/{name}";
        var value = new
        {
            tag_name = tag, html_url = $"{UpdateService.ReleasesPage}/tag/{tag}", draft, prerelease = preview,
            assets = new[] { new { name, state = "uploaded", browser_download_url = url, size = data.Length,
                digest = digest ?? "sha256:" + Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant() } }
        };
        return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(value)) };
    }

    private static async Task Reject<T>(Func<Task> action, string label) where T : Exception
    {
        try { await action(); }
        catch (T) { Check(true, label); return; }
        throw new Exception("Unexpected acceptance: " + label);
    }

    private static async Task TestUpdates(string temp)
    {
        byte[] data = [17, 34, 51, 68];
        string path = Path.Combine(temp, "download.exe");
        Func<HttpResponseMessage> release = () => TestRelease("v3.10.0", data);
        Func<HttpResponseMessage> body = () => new(HttpStatusCode.OK) { Content = new ByteArrayContent(data) };
        using var client = new HttpClient(new TestHandler(request =>
        {
            Check(request.Method == HttpMethod.Get && request.Headers.UserAgent.Count > 0, "GitHub client identified");
            return request.RequestUri!.AbsoluteUri == UpdateService.LatestRelease ? release() : body();
        }));
        var service = new UpdateService(client);
        Task<UpdatePackage?> Lookup(bool installed = false) => service.CheckAsync(new Version(3, 9, 1), installed, default);
        UpdatePackage package = (await Lookup())!;
        Check(package.Version == new Version(3, 10, 0) && !package.Installed, "Numeric version order and standalone package");
        await Reject<InvalidDataException>(() => Lookup(true), "Missing installer never falls back to portable");
        release = () => TestRelease("v3.10.0", data, installed: true);
        Check((await Lookup(true))!.Installed, "Installer selected");
        release = () => TestRelease("v3.9.1", data);
        Check(await Lookup() == null, "No reinstall");
        release = () => TestRelease("3.2.1", data);
        Check(await Lookup() == null, "No downgrade");
        release = () => TestRelease("v3.10.0", data, preview: true);
        await Reject<InvalidDataException>(() => Lookup(), "Skip previews");
        release = () => TestRelease("v3.10.0", data, draft: true);
        await Reject<InvalidDataException>(() => Lookup(), "Skip drafts");
        release = () => TestRelease("v3.10.0-preview", data);
        await Reject<InvalidDataException>(() => Lookup(), "Reject unexpected tag suffixes");
        release = () => TestRelease("v3.10.0", data, foreign: true);
        await Reject<InvalidDataException>(() => Lookup(), "Reject arbitrary asset URL");
        release = () => TestRelease("v3.10.0", data, digest: "");
        await Reject<InvalidDataException>(() => Lookup(), "Reject missing SHA-256");
        release = () => new(HttpStatusCode.TooManyRequests);
        await Reject<InvalidDataException>(() => Lookup(), "Rate limits are not reported as up to date");
        release = () => new(HttpStatusCode.NotFound);
        await Reject<InvalidDataException>(() => Lookup(), "Missing release");
        release = () => new(HttpStatusCode.OK) { Content = new StringContent("{}") };
        await Reject<JsonException>(() => Lookup(), "Incomplete metadata");
        Task Download() => service.DownloadAsync(package, path, null, default);
        await Reject<OperationCanceledException>(() => service.DownloadAsync(package, path, null, new CancellationToken(true)), "Canceled download");
        using var stop = new CancellationTokenSource();
        body = () => new(HttpStatusCode.OK) { Content = new ByteArrayContent(new byte[131072]) };
        await Reject<OperationCanceledException>(() => service.DownloadAsync(package with { Size = 131072 },
            path, new CancelOnProgress(stop), stop.Token), "Cancel during download");
        Check(!File.Exists(path), "Canceled download cleaned up");
        body = () => new(HttpStatusCode.Found) { Headers = { Location = new Uri("https://example.org/test") } };
        await Reject<InvalidDataException>(Download, "Reject redirect to another host");
        body = () => new(HttpStatusCode.OK) { Content = new ByteArrayContent([0]) };
        await Reject<InvalidDataException>(Download, "Wrong size");
        body = () => new(HttpStatusCode.OK) { Content = new ByteArrayContent([0, 1, 2, 3]) };
        await Reject<InvalidDataException>(Download, "Wrong SHA-256");
        Check(!File.Exists(path), "Failed verification leaves no staged file");
        int requests = 0;
        body = () => requests++ == 0
            ? new(HttpStatusCode.Found) { Headers = { Location = new Uri("https://release-assets.githubusercontent.com/test") } }
            : new(HttpStatusCode.OK) { Content = new ByteArrayContent(data) };
        await Download();
        Check(File.ReadAllBytes(path).SequenceEqual(data), "Verified redirected download");
        await Reject<IOException>(Download, "Never overwrite an existing file");
        await Reject<InvalidDataException>(() => Task.Run(() => UpdateInstaller.VerifyIdentity(Environment.ProcessPath!, package)), "Wrong product");
        TestPortableReplacement(temp, path);

        var start = UpdateInstaller.SetupStart("Setup.exe", @"C:\Example App");
        Check(start.ArgumentList.Contains("/NORESTART") && start.ArgumentList.Contains("/NOCLOSEAPPLICATIONS") &&
            start.ArgumentList.Contains("/FGMUUPDATE=1") && start.ArgumentList.Contains(@"/DIR=C:\Example App"),
            "Setup updates the same directory without restarting Windows or closing other apps");
    }

    private static void TestPortableReplacement(string temp, string path)
    {
        string original = Path.Combine(temp, "my app.exe");
        File.WriteAllText(original, "old");
        try
        {
            UpdateInstaller.ReplacePortable(original, path, _ => throw new IOException("Simulated launch failure"));
            throw new Exception("Launch failure not detected.");
        }
        catch (IOException) { }
        Check(File.ReadAllText(original) == "old" && File.Exists(path), "Restore previous executable on failed launch");
        string? started = null;
        UpdateInstaller.ReplacePortable(original, path, command => started = command.FileName);
        Check(started == original && File.Exists(original) && !File.Exists(path) &&
            File.ReadAllText(original + $".{UpdateService.CurrentVersion}.previous") == "old", "Portable filename and previous copy retained");
        File.WriteAllText(path, "newer");
        UpdateInstaller.ReplacePortable(original, path, _ => { });
        Check(File.ReadAllText(original) == "newer" && File.ReadAllText(original + $".{UpdateService.CurrentVersion}.previous") == "old",
            "Existing backup is not overwritten");
    }

    private static void ProbeRunningReplacement()
    {
        // Use a uniquely named copy of this test host, next to its managed assemblies.
        string target = Path.Combine(AppContext.BaseDirectory, $"fgmu-fixture-{Guid.NewGuid():N}.exe");
        string previous = target + $".{UpdateService.CurrentVersion}.previous";
        string staged = target + ".new";
        File.Copy(Environment.ProcessPath!, target);
        try
        {
            File.Copy(target, staged);
            using var child = Process.Start(new ProcessStartInfo(target, "--hold-for-update-test")
                { UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true, CreateNoWindow = true })!;
            try
            {
                Check(child.StandardOutput.ReadLine() == "Ready", "Fixture running");
                UpdateInstaller.ReplacePortable(target, staged, start =>
                {
                    Check(!child.HasExited && File.Exists(previous), "Moved running portable image");
                    start.UseShellExecute = false;
                    start.CreateNoWindow = true;
                    start.ArgumentList.Add("--replacement-test");
                    using var next = Process.Start(start)!;
                    Check(next.WaitForExit(15000) && next.ExitCode == 0, "New test image launches");
                });
            }
            finally
            {
                child.StandardInput.Close();
                Check(child.WaitForExit(15000), "Old test image exits");
            }
        }
        finally
        {
            File.Delete(staged);
            File.Delete(previous);
            File.Delete(target);
        }
        Console.WriteLine("Windows replacement probe: running test EXE moved and replacement launched.");
    }

    private static async Task ProbeRelease(string temp)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(4));
        var service = new UpdateService();
        foreach (bool installed in new[] { true, false })
        {
            var package = await service.CheckAsync(new Version(0, 0, 0), installed, timeout.Token)
                ?? throw new Exception("Expected a published release.");
            string path = Path.Combine(temp, Path.GetFileName(package.Url.LocalPath));
            await service.DownloadAsync(package, path, null, timeout.Token);
            UpdateInstaller.VerifyIdentity(path, package);
            Console.WriteLine($"GitHub: {package.Version} {Path.GetFileName(path)} {package.Size} bytes, SHA-256 and identity verified. Not executed.");
        }
    }
}
