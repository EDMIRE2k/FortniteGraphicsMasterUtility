using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using FortniteCinematicSettings.Models;
using FortniteCinematicSettings.Services;
using Microsoft.Win32;

namespace FortniteCinematicSettings;

public partial class MainWindow : Window
{
    private readonly IniSettingsService _ini;
    private readonly ObservableCollection<QualitySetting> _settings = new(SettingsCatalog.CreateQualitySettings());
    private readonly HashSet<string> _edited = new();
    private readonly IReadOnlyList<PresetDefinition> _presets;
    private readonly ICollectionView _view;
    private readonly bool _persistPreferences;
    private readonly Func<string, string, bool>? _confirm;
    private readonly string _themePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FortniteGraphicsMasterUtility", "theme.txt");
    private IReadOnlyDictionary<string, string> _baseline = new Dictionary<string, string>();
    private IReadOnlyList<SettingChange> _plan = [];
    private string _configPath;
    private string _fingerprint = "";
    private RenderingMode? _savedMode;
    private bool _baselineReadOnly;
    private bool _baselineProtected;
    private bool _preferredReadOnly;
    private bool _syncingProtection;
    private PresetDefinition? _protectedPreset;
    private bool _fileLoaded;
    private bool _featuresEdited;
    private bool _dx12Nanite;
    private bool _dx12RayTracing;
    private bool _ready;
    private bool _updating;

    public MainWindow() : this(null) { }

    public MainWindow(string? configPath, bool persistPreferences = true, IniSettingsService? ini = null,
        Func<string, string, bool>? confirm = null)
    {
        _ini = ini ?? new();
        _configPath = configPath ?? _ini.DefaultConfigPath;
        _persistPreferences = persistPreferences;
        _confirm = confirm;
        InitializeComponent();
        _presets = new[] { new PresetDefinition("Custom / current", "Individual values from your configuration.", false, false, new Dictionary<string, int>()) }
            .Concat(SettingsCatalog.CreatePresets()).ToArray();
        _view = CollectionViewSource.GetDefaultView(_settings);
        _view.Filter = item => item is QualitySetting setting &&
            (ChangedQuality.IsChecked != true || _plan.Any(change => change.Key == setting.Key)) &&
            (setting.Name.Contains(SearchBox.Text.Trim(), StringComparison.OrdinalIgnoreCase) ||
             setting.Key.Contains(SearchBox.Text.Trim(), StringComparison.OrdinalIgnoreCase) ||
             setting.Description.Contains(SearchBox.Text.Trim(), StringComparison.OrdinalIgnoreCase));
        SettingsList.ItemsSource = _view;
        PresetBox.ItemsSource = _presets;
        foreach (var setting in _settings)
            setting.PropertyChanged += (_, args) =>
            {
                if (!_ready || _updating || args.PropertyName != nameof(QualitySetting.Value)) return;
                _edited.Add(setting.Key);
                MarkCustom();
            };

        LoadAppearance();
        var work = SystemParameters.WorkArea;
        MinWidth = Math.Min(MinWidth, work.Width);
        MinHeight = Math.Min(MinHeight, work.Height);
        Width = Math.Min(Width, work.Width);
        Height = Math.Min(Height, work.Height);
        _ready = true;
        SourceInitialized += (_, _) =>
        {
            MicaService.Attach(this, ApplyTheme);
            ApplyTheme();
        };
        Shell.SizeChanged += (_, _) => NavigationColumn.Width = new GridLength(Shell.ActualWidth < 880 ? 196 : 216);
        InitializeMotion();
        Closing += OnClosing;
        ApplyTheme();
        LoadFile();
        InitializeOptimizer();
        InitializeUpdates();
    }

    private RenderingMode? SelectedMode => PerformanceChoice.IsChecked == true ? RenderingMode.Performance :
        Dx12Choice.IsChecked == true ? RenderingMode.DirectX12 : null;
    private bool IsLumen => LumenFixCheck.IsChecked == true;
    private bool TargetReadOnly => _protectedPreset is not null || _preferredReadOnly;
    private bool ProtectionChangedOnDisk => _fileLoaded && TargetReadOnly != _baselineReadOnly;
    private bool HasChanges => _plan.Count > 0 || ProtectionChangedOnDisk;
    private bool HasUserEdits => _plan.Count > 0 || (ProtectionChangedOnDisk && !_baselineProtected);

    private void MarkCustom()
    {
        _updating = true;
        PresetBox.SelectedIndex = 0;
        PresetDescriptionText.Text = "Custom quality settings.";
        _updating = false;
        UpdatePlan();
    }

    private void ResetQuality()
    {
        foreach (var setting in _settings)
        {
            var saved = _baseline.GetValueOrDefault(IniSettingsService.Address(setting.Section, setting.Key));
            setting.Value = int.TryParse(saved, out var value) ? value : 3;
        }
        _dx12Nanite = bool.TryParse(Saved("bUseNanite"), out var nanite) && nanite;
        _dx12RayTracing = bool.TryParse(Saved("bRayTracing"), out var tracing) && tracing;
        NaniteCheck.IsChecked = SelectedMode != RenderingMode.Performance && _dx12Nanite;
        RayTracingCheck.IsChecked = SelectedMode != RenderingMode.Performance && _dx12RayTracing;
        _edited.Clear();
        _featuresEdited = false;
    }

    private void ResetQualityClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: QualitySetting { IsAvailable: true } setting }) return;
        _updating = true;
        _edited.Remove(setting.Key);
        string? saved = _baseline.GetValueOrDefault(IniSettingsService.Address(setting.Section, setting.Key));
        setting.Value = int.TryParse(saved, out int value) ? value : 3;
        _updating = false;
        MarkCustom();
    }

    private bool LoadFile(bool preservePreference = false)
    {
        try
        {
            _updating = true;
            var snapshot = _ini.ReadSnapshot(_configPath);
            _fileLoaded = snapshot.Fingerprint.Length != 0;
            _baseline = snapshot.Values;
            _fingerprint = snapshot.Fingerprint;
            _savedMode = snapshot.Mode;
            LoadFrameSettings();
            ResetBuildCheck();
            _baselineReadOnly = _ini.IsReadOnly(_configPath);
            _baselineProtected = IniSettingsService.ProtectedPreset(_baseline) is not null;
            if (!preservePreference || !_baselineProtected) _preferredReadOnly = _baselineReadOnly;
            LumenFixCheck.IsChecked = false;
            Dx12Choice.IsChecked = _savedMode == RenderingMode.DirectX12;
            PerformanceChoice.IsChecked = _savedMode == RenderingMode.Performance;
            ResetQuality();
            PresetBox.SelectedItem = _presets.Skip(1).FirstOrDefault(p =>
                p.Nanite == NaniteCheck.IsChecked && p.RayTracing == RayTracingCheck.IsChecked &&
                _settings.All(s => _baseline.ContainsKey(IniSettingsService.Address(s.Section, s.Key)) && p.Values[s.Key] == s.Value)) ?? _presets[0];
            PresetDescriptionText.Text = ((PresetDefinition)PresetBox.SelectedItem).Description;
            ConfigPathBox.Text = _configPath;
            RefreshFileState();
            _updating = false;
            UpdateAvailability();
            UpdatePlan();
            return true;
        }
        catch (Exception ex)
        {
            _updating = false;
            _fileLoaded = false;
            _fingerprint = "";
            ConfigPathBox.Text = _configPath;
            FileStatus.Text = "Config unavailable";
            FileStatus.SetResourceReference(TextBlock.ForegroundProperty, "WarningBrush");
            StatusIcon.Text = "\uE7BA";
            ApplyButton.IsEnabled = UndoButton.IsEnabled = UnlockButton.IsEnabled = ReadOnlyCheck.IsEnabled = false;
            GraphicsPage.IsEnabled = QualityPage.IsEnabled = false;
            Notify(ex.Message, true);
            return false;
        }
    }

    private void RefreshFileState()
    {
        bool exists = _fileLoaded;
        GraphicsPage.IsEnabled = QualityPage.IsEnabled = true;
        FileStatus.Text = !exists ? "Config missing" : _baselineReadOnly ? "Config locked" : "Config connected";
        FileStatus.SetResourceReference(TextBlock.ForegroundProperty, exists ? "SuccessBrush" : "WarningBrush");
        StatusIcon.Text = !exists ? "\uE7BA" : _baselineReadOnly ? "\uE72E" : "\uE73E";
        SavedModeText.Text = _savedMode switch
        {
            RenderingMode.Performance => "Saved: Performance",
            RenderingMode.DirectX12 => "Saved: DirectX 12",
            _ => "Saved: other / not set"
        };
        ProtectionText.Text = !exists ? "No configuration file selected." : _baselineReadOnly ? "File status: read-only" : "File status: writable";
        OpenFolderButton.IsEnabled = Directory.Exists(Path.GetDirectoryName(_configPath));
        LoadBackupHistory();
    }

    private void UpdateProtection()
    {
        // Evaluate the actual output, including values left untouched by Performance or Lumen Fix.
        var pending = new Dictionary<string, string>(_baseline, StringComparer.OrdinalIgnoreCase);
        foreach (var change in _plan) pending[IniSettingsService.Address(change.Section, change.Key)] = change.After;
        _protectedPreset = !IsLumen && PresetBox.SelectedItem is PresetDefinition { RequiresReadOnly: true } preset
            ? preset : IniSettingsService.ProtectedPreset(pending);
        bool required = _protectedPreset is not null;
        _syncingProtection = true;
        try { ReadOnlyCheck.IsChecked = TargetReadOnly; }
        finally { _syncingProtection = false; }
        ReadOnlyCheck.IsEnabled = _fileLoaded && !required;
        UnlockButton.IsEnabled = _fileLoaded && _baselineReadOnly && !_baselineProtected && !required;
        ProtectionRequiredLabel.Visibility = Show(required);
        ReadOnlyHint.Text = required
            ? "Prevents Fortnite from resetting this preset. Other in-game settings cannot be saved."
            : "Recommended to prevent resets. Fortnite cannot save other settings while locked.";
        if (_baselineProtected && _baselineReadOnly)
            ProtectionText.Text = "To unlock, select another preset, turn off Read Only, then apply.";
    }

    private void UpdateAvailability()
    {
        bool performance = SelectedMode == RenderingMode.Performance;
        _updating = true;
        NaniteCheck.IsChecked = IsLumen ? bool.TryParse(Saved("bUseNanite"), out var enabled) && enabled : !performance && _dx12Nanite;
        RayTracingCheck.IsChecked = IsLumen || (!performance && _dx12RayTracing);
        _updating = false;
        PresetDescriptionText.Text = IsLumen ? "Preset paused while Lumen Fix is active." :
            PresetBox.SelectedItem is PresetDefinition preset ? preset.Description : "";
        PresetBox.IsEnabled = !IsLumen;
        Dx12Choice.IsEnabled = PerformanceChoice.IsEnabled = !IsLumen;
        NaniteCheck.IsEnabled = RayTracingCheck.IsEnabled = !IsLumen && !performance;
        LumenFixCheck.IsEnabled = _savedMode == RenderingMode.DirectX12 && SelectedMode == RenderingMode.DirectX12;
        LumenDescription.Text = LumenFixCheck.IsEnabled
            ? "Only applies tier 3 global illumination and ray tracing."
            : "Requires DirectX 12 to be selected and saved first.";
        FrameControls.IsEnabled = !IsLumen;
        foreach (var setting in _settings) setting.IsAvailable = !IsLumen && (!performance || !IniSettingsService.RequiresFullRenderer(setting));
        RendererHint.Text = IsLumen ? "Locked while Lumen Fix is active." :
            performance ? "Lightweight DX12 without Nanite or ray tracing." :
            SelectedMode is null ? "Choose a mode before applying graphics edits." :
            "Full graphics with Nanite and Lumen support.";
        ApplyLabel.Text = IsLumen ? "Apply Lumen Fix" : "Apply settings";
    }

    private void UpdatePlan()
    {
        if (!_ready || _updating) return;
        OperationText.Visibility = Visibility.Collapsed;
        var plan = _ini.CreatePlan(_baseline, _settings.Where(s => _edited.Contains(s.Key)),
            NaniteCheck.IsChecked == true, RayTracingCheck.IsChecked == true, SelectedMode, IsLumen);
        bool changedToPerformance = SelectedMode == RenderingMode.Performance && SelectedMode != _savedMode;
        var changes = plan.Where(c => IsLumen || c.Key is not ("bUseNanite" or "bRayTracing") || _featuresEdited || changedToPerformance).ToList();
        if (!IsLumen) AppendFrameChanges(changes);
        _plan = changes;
        foreach (var setting in _settings)
        {
            var change = _plan.FirstOrDefault(c => c.Key == setting.Key);
            setting.ResetHint = change is not null && setting.IsAvailable ? $"Reset {setting.Name} to saved value: {change.Before}" : null;
            setting.InactiveValue = null;
            if (!setting.IsAvailable)
            {
                string? raw = change?.After ?? _baseline.GetValueOrDefault(IniSettingsService.Address(setting.Section, setting.Key));
                setting.InactiveValue = int.TryParse(raw, out var value)
                    ? SettingsCatalog.QualityOptions.FirstOrDefault(o => o.Value == value)?.DisplayName ?? value.ToString()
                    : "Not set";
            }
        }
        UpdateProtection();
        UpdateReview();
        FilterQuality();
        int count = _plan.Count + (ProtectionChangedOnDisk ? 1 : 0);
        NavChangeCount.Text = count > 0 ? count.ToString() : "";
        ChangeBadge.Visibility = count > 0 ? Visibility.Visible : Visibility.Collapsed;
        PendingText.Text = count == 0 ? "No pending changes" : $"{count} pending change{(count == 1 ? "" : "s")}";
        ChangesSummary.Text = count == 0 ? "Nothing to review." :
            $"{count} pending change{(count == 1 ? "" : "s")}" +
            (ProtectionChangedOnDisk ? $" including file protection ({(TargetReadOnly ? "read-only" : "writable")})." : ".");
        bool rendererChanged = _plan.Any(c => c.Section == IniSettingsService.RendererSection);
        ApplyHint.Text = !_fileLoaded ? "Choose a file in File & recovery." :
            _protectedPreset is not null && ProtectionChangedOnDisk ? "Apply to back up and lock the file." :
            rendererChanged ? "Restart Fortnite after applying." : "Automatic backup before applying.";
        DiscardButton.IsEnabled = HasUserEdits;
        RefreshUpdateAction();
        ApplyButton.IsEnabled = _fileLoaded && HasChanges && (SelectedMode.HasValue || _plan.Count == 0);
        var text = new StringBuilder();
        foreach (var group in _plan.GroupBy(x => x.Section))
        {
            text.AppendLine(group.Key);
            foreach (var change in group) text.AppendLine($"{change.Key}={change.After}");
            text.AppendLine();
        }
        PreviewBox.Text = text.Length == 0 ? "; No INI value changes." : text.ToString();
        bool photo = _protectedPreset?.RequiresWarning == true;
        WarningText.Text = IsLumen ? "Lumen Fix cannot add missing hardware support. Visual quality and performance depend on the GPU and game version." :
            photo ? "Photography: screenshots only. Certain outfits can cause severe visual glitches and performance drops. Upscaling recommended." :
            "Cinematic settings demand a powerful GPU. Use DLSS or upscaling, especially below RTX 4090 / 5090.";
    }

    private void RendererChanged(object sender, RoutedEventArgs e)
    {
        if (!_ready || _updating) return;
        UpdateAvailability();
        UpdatePlan();
    }

    private void PresetChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_ready || _updating || IsLumen || PresetBox.SelectedItem is not PresetDefinition preset) return;
        PresetDescriptionText.Text = preset.Description;
        if (preset.Values.Count == 0)
        {
            _updating = true;
            ResetQuality();
            _updating = false;
            UpdatePlan();
            return;
        }
        _updating = true;
        foreach (var setting in _settings)
        {
            if (preset.Values.TryGetValue(setting.Key, out int value))
            {
                setting.Value = value;
                _edited.Add(setting.Key);
            }
        }
        _dx12Nanite = preset.Nanite;
        _dx12RayTracing = preset.RayTracing;
        NaniteCheck.IsChecked = SelectedMode != RenderingMode.Performance && preset.Nanite;
        RayTracingCheck.IsChecked = SelectedMode != RenderingMode.Performance && preset.RayTracing;
        _featuresEdited = true;
        _updating = false;
        UpdatePlan();
    }

    private void FeatureChanged(object sender, RoutedEventArgs e)
    {
        if (!_ready || _updating) return;
        _featuresEdited = true;
        _dx12Nanite = NaniteCheck.IsChecked == true;
        _dx12RayTracing = RayTracingCheck.IsChecked == true;
        MarkCustom();
    }

    private void ProtectionChanged(object sender, RoutedEventArgs e)
    {
        if (!_ready || _updating || _syncingProtection) return;
        if (_protectedPreset is null) _preferredReadOnly = ReadOnlyCheck.IsChecked == true;
        UpdatePlan();
    }

    private void LumenChanged(object sender, RoutedEventArgs e)
    {
        if (!_ready || _updating) return;
        bool rejected = IsLumen && (_savedMode != RenderingMode.DirectX12 || SelectedMode != RenderingMode.DirectX12);
        if (rejected)
        {
            _updating = true;
            LumenFixCheck.IsChecked = false;
            _updating = false;
        }
        UpdateAvailability();
        UpdatePlan();
        if (rejected) Notify("Apply DirectX 12 first. Lumen Fix cannot be combined with a renderer change.", true);
    }

    private void Navigate(object sender, RoutedEventArgs e)
    {
        if (!_ready || sender is not RadioButton button) return;
        SwitchPage(button);
        OptimizerFooter.Visibility = Show(button == OptimizerNav);
        Footer.Visibility = Show(button != OptimizerNav && button != UpdatesNav);
        HeaderRefreshButton.Visibility = Show(button != AppearanceNav && button != UpdatesNav);
        HeaderRefreshButton.ToolTip = button == OptimizerNav ? "Scan Windows and NVIDIA settings" : "Reload saved settings";
        System.Windows.Automation.AutomationProperties.SetName(HeaderRefreshButton, (string)HeaderRefreshButton.ToolTip);
        PageTitle.Text = button == ChangesNav ? "Changes" : button == UpdatesNav ? "Updates" : button.Content.ToString();
        if (button == ChangesNav) ChangesScroll.ScrollToTop();
        if (button == OptimizerNav) UpdateOptimizerButtons();
    }

    private static Visibility Show(bool visible) => visible ? Visibility.Visible : Visibility.Collapsed;

    private void ConnectionClick(object sender, RoutedEventArgs e) => RecoveryNav.IsChecked = true;
    private void BackToGraphics(object sender, RoutedEventArgs e) => GraphicsNav.IsChecked = true;
    private void SearchChanged(object sender, TextChangedEventArgs e) => FilterQuality(true);
    private void QualityFilterChanged(object sender, RoutedEventArgs e) => FilterQuality(true);

    private void FilterQuality(bool resetPosition = false)
    {
        if (!_ready) return;
        if (resetPosition || ChangedQuality.IsChecked == true) _view.Refresh();
        if (resetPosition) QualityScroll.ScrollToTop();
        ClearSearch.Visibility = Show(SearchBox.Text.Length != 0);
        SearchPlaceholder.Visibility = Show(SearchBox.Text.Length == 0);
        NoResultsText.Visibility = Show(_view.IsEmpty);
        NoResultsText.Text = ChangedQuality.IsChecked == true && SearchBox.Text.Length == 0
            ? "No quality settings have changed." : "No matching quality settings.";
        int count = SettingsList.Items.Count;
        QualitySummary.Text = IsLumen ? "Showing Lumen Fix values. Manual edits are paused." :
            SelectedMode == RenderingMode.Performance ? "Performance mode excludes full DX12 lighting controls." :
            $"{count} quality setting{(count == 1 ? "" : "s")}";
    }

    private void ClearSearchClick(object sender, RoutedEventArgs e)
    {
        SearchBox.Clear();
        SearchBox.Focus();
    }

    private void WindowKeyDown(object sender, KeyEventArgs e)
    {
        if (_optimizerBusy || _downloading) return;
        if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control)
        {
            QualityNav.IsChecked = true;
            SearchBox.Focus();
            SearchBox.SelectAll();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape && SearchBox.IsKeyboardFocused && SearchBox.Text.Length > 0)
        {
            SearchBox.Clear();
            e.Handled = true;
        }
    }

    private void ApplyClick(object sender, RoutedEventArgs e)
    {
        if (!_fileLoaded || !HasChanges || (!SelectedMode.HasValue && _plan.Count > 0)) return;
        try
        {
            if (_ini.IsFortniteRunning())
            {
                Notify("Close Fortnite before applying, then try again.", true);
                return;
            }
            if (IsLumen && _ini.ReadRenderingMode(_configPath) != RenderingMode.DirectX12)
                throw new InvalidOperationException("Apply DirectX 12 before using Lumen Fix.");
            bool photo = !IsLumen && _protectedPreset?.RequiresWarning == true && _plan.Count > 0;
            if (photo && !Confirm("Photography is for screenshots only. Certain outfits can cause severe graphical glitches and major performance drops.\n\nApply these values?", "Photography")) return;
            if (photo && _ini.IsFortniteRunning()) throw new InvalidOperationException("Close Fortnite before applying, then try again.");
            if (_ini.IsReadOnly(_configPath) != _baselineReadOnly)
                throw new InvalidOperationException("File protection changed outside the app. Reload it before applying.");
            bool rendererChanged = _plan.Any(c => c.Section == IniSettingsService.RendererSection);
            string backup = _ini.ApplyChanges(_configPath, _plan, TargetReadOnly, _fingerprint);
            if (!LoadFile(preservePreference: true)) return;
            Notify("Settings saved. Backup created." + (_baselineReadOnly ? " Read Only is on." : "") +
                (rendererChanged ? " Restart Fortnite to use the new renderer." : ""));
            OperationText.ToolTip = backup;
        }
        catch (Exception ex) { Notify(ex.Message, true); }
    }

    private bool CanDiscard() => !HasUserEdits || Confirm("Discard your pending changes?", "Unsaved changes");

    private void RefreshClick(object sender, RoutedEventArgs e)
    {
        if (OptimizerNav.IsChecked == true) { OptimizerScanClick(sender, e); return; }
        if (CanDiscard() && LoadFile()) Notify("Reloaded from file.");
    }

    private void DiscardClick(object sender, RoutedEventArgs e) { if (LoadFile()) Notify("Pending edits discarded."); }

    private void ChooseFileClick(object sender, RoutedEventArgs e)
    {
        if (!CanDiscard()) return;
        var dialog = new OpenFileDialog
        {
            Title = "Choose Fortnite configuration",
            Filter = "Fortnite settings|GameUserSettings.ini|INI files|*.ini",
            FileName = "GameUserSettings.ini"
        };
        if (dialog.ShowDialog(this) != true) return;
        _configPath = dialog.FileName;
        LoadFile();
    }

    private void DetectFileClick(object sender, RoutedEventArgs e)
    {
        if (!CanDiscard()) return;
        _configPath = _ini.DefaultConfigPath;
        if (!LoadFile()) return;
        Notify(File.Exists(_configPath) ? "Fortnite configuration found." : "Launch Fortnite once or choose its configuration file.", !File.Exists(_configPath));
    }

    private void OpenFolderClick(object sender, RoutedEventArgs e)
    {
        try { Process.Start(new ProcessStartInfo("explorer.exe", $"\"{Path.GetDirectoryName(_configPath)}\"") { UseShellExecute = true }); }
        catch (Exception ex) { Notify(ex.Message, true); }
    }

    private void UnlockClick(object sender, RoutedEventArgs e)
    {
        try
        {
            if (_protectedPreset is not null || _baselineProtected) throw new InvalidOperationException("Apply a different quality preset before unlocking.");
            if (_ini.IsFortniteRunning()) throw new InvalidOperationException("Close Fortnite before unlocking the file.");
            _ini.Unlock(_configPath, _fingerprint);
            _baselineReadOnly = false;
            _preferredReadOnly = false;
            RefreshFileState();
            UpdatePlan();
            Notify("File unlocked. Fortnite can save settings again.");
        }
        catch (Exception ex) { Notify(ex.Message, true); }
    }

    private void CopyPreviewClick(object sender, RoutedEventArgs e)
    {
        try { Clipboard.SetText(PreviewBox.Text); Notify("Pending values copied."); }
        catch (Exception ex) { Notify(ex.Message, true); }
    }

    private void HelpClick(object sender, RoutedEventArgs e)
    {
        try { Process.Start(new ProcessStartInfo("https://www.epicgames.com/help/c-34254770/c-Trending_0/a22616652?lang=en-US") { UseShellExecute = true }); }
        catch (Exception ex) { Notify(ex.Message, true); }
    }

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        if (_downloading) { e.Cancel = true; CancelUpdate(true); return; }
        if (_optimizerBusy) { e.Cancel = true; OptimizerStatus.Text = "Wait for the current optimizer operation to finish."; return; }
        if (!CanDiscard()) e.Cancel = true;
    }

    private bool Confirm(string message, string title) => _confirm?.Invoke(message, title) ??
        MessageBox.Show(this, message, title, MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes;

    private void Notify(string message, bool error = false)
    {
        OperationText.Text = message;
        OperationText.SetResourceReference(TextBlock.ForegroundProperty, error ? "WarningBrush" : "SuccessBrush");
        OperationText.Visibility = Visibility.Visible;
        OperationText.ToolTip = message;
    }
}
