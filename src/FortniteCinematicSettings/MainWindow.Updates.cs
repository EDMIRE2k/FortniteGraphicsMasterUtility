using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;
using FortniteCinematicSettings.Services;

namespace FortniteCinematicSettings;

public partial class MainWindow
{
    internal UpdateService Updater { get; init; } = new();
    private readonly DispatcherTimer _updateTimer = new() { Interval = TimeSpan.FromHours(12) };
    private readonly bool _installed = UpdateInstaller.IsInstalled();
    private Mutex? _installedMutex;
    private CancellationTokenSource? _updateRequest;
    private UpdatePackage? _available;
    private bool _downloading, _cancelRequested, _closeAfterCancel, _closed;
    private string UpdatePreferencePath => Path.Combine(Path.GetDirectoryName(_themePath)!, "updates.json");

    private void InitializeUpdates()
    {
        AboutVersion.Text = $"Version {UpdateService.CurrentVersion}  |  EDMIRE from Admiration Studios";
        UpdateVersion.Text = $"Version {UpdateService.CurrentVersion}  |  {(_installed ? "Installed" : "Standalone")}";
        AutomaticUpdates.IsChecked = true;
        SetUpdateStatus("No update check yet", "Stable releases from GitHub.");
        if (_persistPreferences)
        {
            if (_installed)
            {
                _installedMutex = new Mutex(false, @"Local\FGMU.Installed");
                _ = Task.Run(UpdateInstaller.CleanInstalledDownloads);
            }
            try
            {
                if (File.Exists(UpdatePreferencePath))
                    AutomaticUpdates.IsChecked = JsonSerializer.Deserialize<bool>(File.ReadAllText(UpdatePreferencePath));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                AutomaticUpdates.IsChecked = false;
                PreferenceError("Could not read your preference. Automatic checks are off.");
            }
            _updateTimer.Tick += async (_, _) => await CheckForUpdatesAsync();
            ContentRendered += UpdatesReady;
        }
        Closed += (_, _) =>
        {
            _closed = true;
            _updateTimer.Stop();
            _updateRequest?.Cancel();
            _installedMutex?.Dispose();
        };
    }

    private void PreferenceError(string message)
    {
        UpdatePreferenceError.Visibility = Show(message.Length > 0);
        UpdatePreferenceError.Text = message;
    }

    private async void UpdatesReady(object? sender, EventArgs e)
    {
        ContentRendered -= UpdatesReady;
        if (AutomaticUpdates.IsChecked != true) return;
        _updateTimer.Start();
        await CheckForUpdatesAsync();
    }

    private async void AutomaticUpdatesClick(object sender, RoutedEventArgs e)
    {
        if (!_persistPreferences) return;
        bool enabled = AutomaticUpdates.IsChecked == true;
        _updateTimer.IsEnabled = enabled;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(UpdatePreferencePath)!);
            File.WriteAllText(UpdatePreferencePath, JsonSerializer.Serialize(enabled));
            PreferenceError("");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            PreferenceError("Could not save this preference. It applies only until you close the app.");
        }
        if (enabled) await CheckForUpdatesAsync();
    }

    private void SetUpdateStatus(string status, string details, string icon = "\uE895", string color = "AccentInkBrush")
    {
        UpdateStatus.Text = status;
        UpdateDetails.Text = details;
        UpdateIcon.Text = icon;
        UpdateIcon.SetResourceReference(TextBlock.ForegroundProperty, color);
    }

    private void RefreshUpdateAction()
    {
        bool offered = _available is not null;
        bool busy = _updateRequest is not null;
        CheckUpdatesButton.Visibility = Show(!_downloading);
        CheckUpdatesButton.IsEnabled = !busy;
        AutomaticUpdates.IsEnabled = !busy;
        UpdateBadge.Visibility = Show(offered);
        AutomationProperties.SetName(UpdatesNav, offered ? "Updates, new version available" : "Updates");
        UpdateProgress.Visibility = Show(busy);
        UpdateProgress.IsIndeterminate = busy && !_downloading;
        UpdateActions.Visibility = Show(offered && (!busy || _downloading));
        InstallUpdateButton.Visibility = Show(!_downloading);
        InstallUpdateButton.IsEnabled = offered && !busy && !HasUserEdits && !_optimizerBusy;
        CancelUpdateButton.Visibility = Show(_downloading);
        UpdateHint.Text = _downloading ? "Verifying the download before restarting." :
            HasUserEdits ? "Apply or discard pending graphics changes first." :
            _installed ? "The installer will update and reopen this app." :
            "Keeps a copy of the previous standalone version.";
    }

    private async void CheckUpdatesClick(object sender, RoutedEventArgs e) => await CheckForUpdatesAsync();

    private async Task CheckForUpdatesAsync()
    {
        if (_closed || _updateRequest is not null) return;
        using var request = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        _updateRequest = request;
        SetUpdateStatus("Checking for updates...", "Looking for the latest stable release on GitHub.", "\uE72C");
        RefreshUpdateAction();
        try
        {
            _available = await Updater.CheckAsync(UpdateService.CurrentVersion, _installed, request.Token);
            if (_closed) return;
            if (_available is null)
                SetUpdateStatus("You're up to date", $"Last checked {DateTime.Now:g}", "\uE73E", "SuccessBrush");
            else
                SetUpdateStatus($"Version {_available.Version} available", $"{(_installed ? "Installer" : "Standalone")}  |  {_available.Size / 1048576d:0.0} MB");
        }
        catch (Exception ex)
        {
            _available = null;
            if (!_closed) ShowUpdateError("Could not check for updates", ex);
        }
        finally
        {
            _updateRequest = null;
            if (!_closed) RefreshUpdateAction();
        }
    }

    private void ShowUpdateError(string title, Exception error)
    {
        string detail = error switch
        {
            HttpRequestException => "Could not reach GitHub. Check your connection and try again.",
            OperationCanceledException => "The request timed out. Try again.",
            JsonException => "GitHub returned an unexpected response. Try again later.",
            UnauthorizedAccessException => "The folder is not writable. Use Release notes to update manually.",
            _ => error.Message
        };
        SetUpdateStatus(title, detail, "\uE7BA", "WarningBrush");
    }

    private async void InstallUpdateClick(object sender, RoutedEventArgs e)
    {
        if (_available is not { } package || _updateRequest is not null || HasUserEdits || _optimizerBusy) return;
        if (!Confirm($"Download version {package.Version} from GitHub, verify it, and restart the utility?\n\n" +
            "Fortnite settings and backups will not be changed.", "Update and restart")) return;
        if (_available != package || _updateRequest is not null || _closed) return;

        using var request = new CancellationTokenSource(TimeSpan.FromMinutes(10));
        _updateRequest = request;
        _downloading = true;
        _closeAfterCancel = _cancelRequested = false;
        NavigationItems.IsEnabled = ConnectionButton.IsEnabled = false;
        UpdateProgress.Value = 0;
        CancelUpdateButton.IsEnabled = true;
        RefreshUpdateAction();
        SetUpdateStatus($"Downloading version {package.Version}", "Starting download...");
        bool restart = false;
        string? downloaded = null;
        try
        {
            string path = UpdateInstaller.CreateDownloadPath(package);
            var progress = new Progress<int>(percent =>
            {
                if (_updateRequest != request || request.IsCancellationRequested) return;
                UpdateProgress.Value = percent;
                UpdateDetails.Text = percent == 100 ? "Checking SHA-256..." : $"{percent}% of {package.Size / 1048576d:0.0} MB";
            });
            await Updater.DownloadAsync(package, path, progress, request.Token);
            downloaded = path;
            request.Token.ThrowIfCancellationRequested();
            if (HasUserEdits || _optimizerBusy) throw new InvalidOperationException("Finish pending work before restarting.");
            UpdateInstaller.Install(path, package);
            restart = true;
        }
        catch (OperationCanceledException) when (_cancelRequested)
        {
            SetUpdateStatus("Update canceled", $"Version {package.Version} is still available.");
        }
        catch (Exception ex) { ShowUpdateError("Update not installed", ex); }
        finally
        {
            if (!restart && downloaded is not null)
            {
                try { File.Delete(downloaded); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
            _updateRequest = null;
            _downloading = false;
            NavigationItems.IsEnabled = ConnectionButton.IsEnabled = true;
            RefreshUpdateAction();
        }
        if (restart || _closeAfterCancel) Close();
    }

    private void CancelUpdateClick(object sender, RoutedEventArgs e) => CancelUpdate(false);

    private void CancelUpdate(bool closeAfterCancel)
    {
        _cancelRequested = true;
        _closeAfterCancel |= closeAfterCancel;
        CancelUpdateButton.IsEnabled = false;
        _updateRequest?.Cancel();
    }

    private void ReleaseNotesClick(object sender, RoutedEventArgs e)
    {
        try { Process.Start(new ProcessStartInfo(UpdateService.ReleasesPage) { UseShellExecute = true }); }
        catch (Exception ex) { ShowUpdateError("Could not open GitHub", ex); }
    }
}
