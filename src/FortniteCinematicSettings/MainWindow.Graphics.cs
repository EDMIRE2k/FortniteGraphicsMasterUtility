using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using FortniteCinematicSettings.Services;

namespace FortniteCinematicSettings;

public partial class MainWindow
{
    private sealed record LimitOption(decimal? Value, string Label);
    private int _buildGeneration;

    private string? Saved(string key) => _baseline.GetValueOrDefault(IniSettingsService.Address(SettingsCatalog.MainSection, key));

    private void LoadFrameSettings()
    {
        var limits = new[] { 30, 60, 90, 120, 144, 160, 165, 180, 200, 240, 360, 0 }
            .Select(n => new LimitOption(n, n == 0 ? "Unlimited" : $"{n} FPS")).ToList();
        decimal? saved = SavedLimit();
        if (!limits.Any(x => x.Value == saved))
            limits.Insert(0, new(saved, saved.HasValue ? $"{saved:G29} FPS (saved)" : "Not set / unknown"));
        FrameLimitBox.ItemsSource = limits;
        FrameLimitBox.SelectedItem = limits.First(x => x.Value == saved);
        VSyncCheck.IsChecked = bool.TryParse(Saved("bUseVSync"), out bool sync) && sync;
        MotionBlurCheck.IsChecked = bool.TryParse(Saved("bMotionBlur"), out bool blur) && blur;
        UpdateFrameHint();
    }

    private decimal? SavedLimit() => decimal.TryParse(Saved("FrameRateLimit"), NumberStyles.AllowDecimalPoint,
        CultureInfo.InvariantCulture, out decimal value) ? value : null;

    private void FrameChanged(object sender, RoutedEventArgs e)
    {
        if (!_ready || _updating || IsLumen) return;
        UpdateFrameHint();
        UpdatePlan();
    }

    private void UpdateFrameHint()
    {
        string lobby = int.TryParse(Saved("FrontendFrameRateLimit"), out int fps) && fps > 0 ? $"Lobby limit: {fps} FPS. " : "";
        FrameHint.Text = (lobby + (VSyncCheck.IsChecked == true ? "V-Sync can limit FPS to display refresh." :
            FrameLimitBox.SelectedItem is LimitOption { Value: 0 } ? "Unlimited can increase heat." : "")).Trim();
        FrameHint.Visibility = Show(FrameHint.Text.Length > 0);
    }

    private void AppendFrameChanges(List<SettingChange> plan)
    {
        void Add(string key, string after) => plan.Add(new(SettingsCatalog.MainSection, key, Saved(key) ?? "(not set)", after));
        if (FrameLimitBox.SelectedItem is LimitOption { Value: decimal limit } && limit != SavedLimit())
            Add("FrameRateLimit", limit.ToString("F6", CultureInfo.InvariantCulture));
        void Flag(string key, CheckBox control)
        {
            bool saved = bool.TryParse(Saved(key), out var state) && state;
            if (control.IsChecked is bool value && value != saved) Add(key, value.ToString());
        }
        Flag("bUseVSync", VSyncCheck);
        Flag("bMotionBlur", MotionBlurCheck);
    }

    private void ResetBuildCheck()
    {
        _buildGeneration++;
        BuildScanButton.IsEnabled = File.Exists(_configPath);
        BuildSummary.Text = "Build & compatibility";
        BuildDetails.Text = "Saved renderer, graphics keys and last launch";
    }

    private async void BuildScanClick(object sender, RoutedEventArgs e)
    {
        int generation = ++_buildGeneration;
        string path = _configPath;
        BuildScanButton.IsEnabled = false;
        BuildSummary.Text = "Checking saved settings...";
        BuildDetails.Text = "";
        try
        {
            string? log = Path.GetFullPath(path).Equals(_ini.DefaultConfigPath, StringComparison.OrdinalIgnoreCase)
                ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FortniteGame", "Saved", "Logs", "FortniteGame.log")
                : null;
            var result = await Task.Run(() =>
            {
                var snapshot = _ini.ReadSnapshot(path);
                if (snapshot.Fingerprint.Length == 0) throw new IOException("Configuration no longer available.");
                return (snapshot.Fingerprint, Report: FortniteBuildCheck.Inspect(snapshot, log));
            });
            if (generation != _buildGeneration) return;
            BuildSummary.Text = result.Report.Summary;
            BuildDetails.Text = (result.Fingerprint != _fingerprint ? "File changed since loading. Refresh before applying.\n" : "") + result.Report.Details;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            if (generation == _buildGeneration) BuildSummary.Text = "Check unavailable: " + ex.Message;
        }
        finally { if (generation == _buildGeneration) BuildScanButton.IsEnabled = File.Exists(path); }
    }
}
