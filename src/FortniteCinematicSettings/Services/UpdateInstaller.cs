using System.Diagnostics;
using System.IO;
using FortniteCinematicSettings.Services.Optimizer;
using Microsoft.Win32;

namespace FortniteCinematicSettings.Services;

internal static class UpdateInstaller
{
    private const string AppName = "Fortnite Graphics Master Utility";
    private const string ExeName = "FortniteGraphicsMasterUtility.exe";
    private const string UninstallKey = @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Uninstall\{0CC6A89E-8FB2-42A8-AE13-9C6CE3CA0C35}_is1";
    private static readonly string AppPath = Environment.ProcessPath!;
    private static readonly string AppDirectory = Path.GetDirectoryName(AppPath)!;
    private static readonly string SetupCache = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "FortniteGraphicsMasterUtility", "Updates");

    internal static bool IsInstalled()
    {
        if (!Path.GetFileName(AppPath).Equals(ExeName, StringComparison.OrdinalIgnoreCase)) return false;
        try
        {
            if (Registry.GetValue(UninstallKey, "InstallLocation", null) is string location &&
                Path.TrimEndingDirectorySeparator(location).Equals(AppDirectory, StringComparison.OrdinalIgnoreCase)) return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
        return File.Exists(Path.Combine(AppDirectory, "unins000.dat")) && File.Exists(Path.Combine(AppDirectory, "unins000.exe"));
    }

    internal static string CreateDownloadPath(UpdatePackage package)
    {
        if (OptimizerBridge.IsAdministrator)
            throw new InvalidOperationException("Reopen the utility without administrator privileges to update.");
        if (package.Installed != IsInstalled() || package.Version <= UpdateService.CurrentVersion ||
            File.Exists(Path.Combine(AppDirectory, "FortniteGraphicsMasterUtility.dll")))
            throw new InvalidOperationException("Open a published copy of the utility to update.");
        if (package.Installed) Directory.CreateDirectory(SetupCache);
        return Path.Combine(package.Installed ? SetupCache : AppDirectory,
            $"FGMU-{package.Version}-{Guid.NewGuid():N}.exe");
    }

    internal static void CleanInstalledDownloads()
    {
        try
        {
            var cache = new DirectoryInfo(SetupCache);
            if (!cache.Exists || cache.Attributes.HasFlag(FileAttributes.ReparsePoint)) return;
            foreach (var file in cache.EnumerateFiles("FGMU-*.exe"))
            {
                string[] parts = Path.GetFileNameWithoutExtension(file.Name).Split('-');
                if (parts is not ["FGMU", var version, var id] || !Guid.TryParseExact(id, "N", out _) ||
                    !Version.TryParse(version, out var number) || number > UpdateService.CurrentVersion ||
                    file.Attributes.HasFlag(FileAttributes.ReparsePoint) || file.LastWriteTimeUtc > DateTime.UtcNow.AddHours(-24)) continue;
                file.Delete();
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    internal static void VerifyIdentity(string path, UpdatePackage package)
    {
        FileVersionInfo info = FileVersionInfo.GetVersionInfo(path);
        if (info.ProductName?.TrimEnd() != AppName || info.FileMajorPart != package.Version.Major ||
            info.FileMinorPart != package.Version.Minor || info.FileBuildPart != package.Version.Build || info.FilePrivatePart != 0 ||
            info.FileDescription?.TrimEnd() != (package.Installed ? AppName + " Setup" : Path.GetFileNameWithoutExtension(ExeName)))
            throw new InvalidDataException("The downloaded app or version did not match the release.");
    }

    internal static ProcessStartInfo SetupStart(string setup, string directory)
    {
        var start = new ProcessStartInfo(setup) { UseShellExecute = true };
        foreach (string arg in new[] { "/SP-", "/SILENT", "/NORESTART", "/NOCLOSEAPPLICATIONS", "/FGMUUPDATE=1", "/DIR=" + directory })
            start.ArgumentList.Add(arg);
        return start;
    }

    internal static void Install(string path, UpdatePackage package)
    {
        VerifyIdentity(path, package);
        if (package.Installed)
        {
            Start(SetupStart(path, AppDirectory));
            return;
        }
        ReplacePortable(AppPath, path, Start);
    }

    private static void Start(ProcessStartInfo info)
    {
        using var process = Process.Start(info) ?? throw new IOException("Windows could not start the update.");
    }

    internal static void ReplacePortable(string target, string staged, Action<ProcessStartInfo> launch)
    {
        // Keep the mapped image on the same volume until Windows releases it on exit.
        string previous = target + $".{UpdateService.CurrentVersion}.previous";
        if (File.Exists(previous)) previous += "." + Guid.NewGuid().ToString("N");
        File.Move(target, previous);
        bool replaced = false;
        try
        {
            File.Move(staged, target);
            replaced = true;
            launch(new ProcessStartInfo(target) { UseShellExecute = true });
        }
        catch
        {
            if (replaced) File.Move(target, staged);
            File.Move(previous, target);
            throw;
        }
    }
}
