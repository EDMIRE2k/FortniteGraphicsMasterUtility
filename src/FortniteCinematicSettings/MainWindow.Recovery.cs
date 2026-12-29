using System.IO;
using System.Windows;
using System.Windows.Controls;
using FortniteCinematicSettings.Services;

namespace FortniteCinematicSettings;

public partial class MainWindow
{
    private sealed record ReviewRow(string Name, string Key, string Section, string Before, string After);
    private sealed record BackupItem(string Path, string Label);

    private void UpdateReview()
    {
        string Label(string key) => key switch
        {
            "bUseNanite" => "Nanite",
            "bRayTracing" => "Ray tracing",
            "PreferredRHI" => "Graphics API",
            "PreferredFeatureLevel" => "Renderer feature level",
            "FrameRateLimit" => "Gameplay FPS limit",
            "bUseVSync" => "V-Sync",
            "bMotionBlur" => "Motion blur",
            _ => _settings.FirstOrDefault(s => s.Key == key)?.Name ?? key
        };
        var rows = _plan.Select(c => new ReviewRow(Label(c.Key), c.Key, c.DisplaySection, c.Before, c.After)).ToList();
        if (ProtectionChangedOnDisk)
            rows.Add(new("File protection", "Read-only attribute", "File attributes", _baselineReadOnly ? "Read only" : "Writable", TargetReadOnly ? "Read only" : "Writable"));
        ChangesList.ItemsSource = rows;
        CopyButton.IsEnabled = _plan.Count != 0;
        ReviewChanged(this, new RoutedEventArgs());
    }

    private void ReviewChanged(object sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        RawPreview.Visibility = Show(RawChoice.IsChecked == true);
        Comparison.Visibility = Show(CompareChoice.IsChecked == true && HasChanges);
        EmptyReview.Visibility = Show(CompareChoice.IsChecked == true && !HasChanges);
    }

    private void LoadBackupHistory()
    {
        var items = _ini.FindBackups(_configPath).Select((path, index) =>
            new BackupItem(path, (index == 0 ? "Latest  |  " : "") + File.GetLastWriteTime(path).ToString("yyyy-MM-dd  HH:mm:ss.fff"))).ToList();
        BackupBox.ItemsSource = items;
        BackupBox.IsEnabled = items.Count > 0;
        BackupBox.SelectedIndex = items.Count > 0 ? 0 : -1;
        UpdateBackupInfo();
    }

    private void BackupChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_ready && !_updating) UpdateBackupInfo();
    }

    private void UpdateBackupInfo()
    {
        var selected = BackupBox.SelectedItem as BackupItem;
        UndoButton.IsEnabled = selected is not null;
        BackupBox.ToolTip = selected?.Path;
        BackupText.Text = selected is null ? "No backups for this file yet." :
            $"{BackupBox.Items.Count} backup{(BackupBox.Items.Count == 1 ? "" : "s")}. Restoring backs up the current file first. Cinematic and Photography stay read-only.";
    }

    private void RestoreClick(object sender, RoutedEventArgs e)
    {
        if (BackupBox.SelectedItem is not BackupItem selected) return;
        try
        {
            if (_ini.IsFortniteRunning()) { Notify("Close Fortnite before restoring a backup.", true); return; }
            var snapshot = _ini.ReadSnapshot(selected.Path);
            string protection = IniSettingsService.ProtectedPreset(snapshot.Values) is not null ? "The restored preset requires Read Only." : "The restored file will be writable.";
            string prompt = $"Restore {Path.GetFileName(selected.Path)}?\n\nThis replaces the entire INI and discards pending edits. The current file will be backed up first. {protection}";
            string selectedHash = snapshot.Fingerprint;
            if (selectedHash.Length == 0) throw new IOException("The backup was moved or deleted. Reload settings.");
            if (!Confirm(prompt, "Restore backup")) return;
            if (_ini.IsFortniteRunning()) { Notify("Close Fortnite before restoring a backup.", true); return; }
            _ini.RestoreBackup(_configPath, selected.Path, _fingerprint, selectedHash);
            if (LoadFile()) Notify(_baselineReadOnly ? "Backup restored. Read Only is on." : "Backup restored. File is writable.");
        }
        catch (Exception ex) { Notify(ex.Message, true); }
    }
}
