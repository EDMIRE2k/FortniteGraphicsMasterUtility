using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Windows;
using FortniteCinematicSettings.Models;
using FortniteCinematicSettings.Services;
using FortniteCinematicSettings.Services.Optimizer;

namespace FortniteCinematicSettings;

public partial class MainWindow
{
    private readonly ObservableCollection<OptimizerOption> _optimizerOptions = new(OptimizerCatalog.Actions.Select(a => new OptimizerOption(a)));
    private OptimizerStore _optimizerStore = null!;
    private OptimizerGameSettings _optimizerGame = null!;
    private List<OptimizerStep> _optimizerSteps = [];
    private IReadOnlyList<SettingChange> _optimizerGameChanges = [];
    private string _optimizerGameHash = "", _optimizerGamePath = "";
    private bool _optimizerBusy, _optimizerScanned;

    private void InitializeOptimizer()
    {
        _optimizerStore = new(_persistPreferences ? null : Path.Combine(Path.GetTempPath(), "FGMU-preview-" + Guid.NewGuid().ToString("N")));
        _optimizerGame = new(_optimizerStore.Folder);
        OptimizerOptions.ItemsSource = _optimizerOptions;
        foreach (var option in _optimizerOptions)
            option.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(OptimizerOption.IsSelected)) InvalidateOptimizer(); };
        UpdateOptimizerButtons();
    }

    private void InvalidateOptimizer()
    {
        if (!_ready || _optimizerStore is null) return;
        _optimizerScanned = false;
        OptimizerStatus.Text = "Selection changed. Scan to preview current values.";
        UpdateOptimizerButtons();
    }
    private void OptimizerLowestChanged(object sender, RoutedEventArgs e) => InvalidateOptimizer();

    private async void OptimizerScanClick(object sender, RoutedEventArgs e)
    {
        if (_optimizerBusy) return;
        SetOptimizerBusy(true);
        OptimizerProgressBar.Value = 0;
        OptimizerLog.Clear();
        _optimizerSteps.Clear();
        _optimizerGameChanges = [];
        bool completed = false;
        try
        {
            int scanned = 0;
            await Task.Run(() => WindowsOptimizerSystem.PreviewAll((id, step, already, error) => Dispatcher.Invoke(() =>
            {
                var option = _optimizerOptions.Single(x => x.Action.Id == id);
                option.Preview = step is null ? "Skipped: " + error :
                    already ? "Already set: " + step.Before.Display : step.Before.Display + " -> " + step.After.Display;
                if (step is not null && option.IsSelected && !already) _optimizerSteps.Add(step);
                OptimizerProgressBar.Value = ++scanned * 100 / _optimizerOptions.Count;
                LogOptimizer((option.IsSelected ? "Selected: " : "Not selected: ") + option.Action.Name + ": " + option.Preview);
            })));
            if (OptimizerLowestCheck.IsChecked == true)
            {
                _optimizerGamePath = _configPath;
                _optimizerGameHash = _ini.Fingerprint(_configPath);
                _optimizerGameChanges = _optimizerGame.Preview(_configPath);
                foreach (var change in _optimizerGameChanges)
                    LogOptimizer($"Fortnite {change.Key}: {change.Before} -> {change.After}");
                if (_optimizerGameChanges.Count == 0) LogOptimizer("Fortnite lowest settings are already set.");
            }
            else LogOptimizer("Fortnite configuration: excluded. Existing utility settings are preserved.");
            completed = true;
            OptimizerStatus.Text = $"Preview ready: {_optimizerSteps.Count} Windows/NVIDIA change(s), {_optimizerGameChanges.Count} Fortnite value(s).";
        }
        catch (Exception ex) { LogOptimizer(ex.Message); OptimizerStatus.Text = ex.Message; }
        finally { _optimizerScanned = completed; SetOptimizerBusy(false); }
    }

    private async void OptimizerRunClick(object sender, RoutedEventArgs e)
    {
        if (_optimizerBusy || !_optimizerScanned) return;
        if (_ini.IsFortniteRunning()) { OptimizerStatus.Text = "Close Fortnite before optimizing."; return; }
        bool includeGame = OptimizerLowestCheck.IsChecked == true;
        if (includeGame && HasChanges) { OptimizerStatus.Text = "Apply or discard pending Graphics edits before selecting lowest settings."; return; }
        SetOptimizerBusy(true);
        bool gameChanged = false;
        try
        {
            if (includeGame && (_configPath != _optimizerGamePath || _ini.Fingerprint(_configPath) != _optimizerGameHash))
                throw new InvalidOperationException("Fortnite's configuration changed. Scan again.");
            using var sessionLock = AcquireOptimizerSession();
            if (_optimizerStore.Load()?.Pending == true || _optimizerGame.Load()?.Pending == true)
                throw new InvalidOperationException("Undo the existing optimizer backup before starting another run.");
            OptimizerProgressBar.Value = 0;
            var progress = new OptimizerUiProgress(this, p =>
            {
                OptimizerProgressBar.Value = p.Percent * (includeGame && _optimizerGameChanges.Count > 0 ? 0.8 : 1);
                OptimizerStatus.Text = p.Message;
                LogOptimizer(p.Message);
            });
            bool success = _optimizerSteps.Count == 0 || await OptimizerBridge.RunAsync(new(false, _optimizerSteps), progress);
            if (!success) return;
            if (includeGame && _optimizerGameChanges.Count > 0)
            {
                LogOptimizer("Backing up Fortnite configuration and applying the exact previewed lowest-settings values.");
                await Task.Run(() => _optimizerGame.Apply(_optimizerGamePath, _optimizerGameHash, _optimizerGameChanges));
                gameChanged = true;
            }
            OptimizerProgressBar.Value = 100;
            OptimizerStatus.Text = includeGame ? "Optimization complete. Original values are available in Undo." : "Optimization complete. Fortnite settings were not changed.";
            LogOptimizer(OptimizerStatus.Text);
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223) { OptimizerStatus.Text = "Administrator approval was cancelled. No optimizer changes were started."; LogOptimizer(OptimizerStatus.Text); }
        catch (Exception ex) { OptimizerStatus.Text = ex.Message + " Any saved changes remain available in Undo."; LogOptimizer(OptimizerStatus.Text); }
        finally
        {
            _optimizerScanned = false;
            if (gameChanged) LoadFile();
            SetOptimizerBusy(false);
            SaveOptimizerLog();
        }
    }

    private async void OptimizerUndoClick(object sender, RoutedEventArgs e)
    {
        if (_optimizerBusy) return;
        if (_ini.IsFortniteRunning()) { OptimizerStatus.Text = "Close Fortnite before undoing optimization."; return; }
        SetOptimizerBusy(true);
        bool gameRestored = false;
        try
        {
            using var sessionLock = AcquireOptimizerSession();
            var progress = new OptimizerUiProgress(this, p => { OptimizerProgressBar.Value = p.Percent; OptimizerStatus.Text = p.Message; LogOptimizer(p.Message); });
            bool systemOk = false, gameOk = false;
            try
            {
                systemOk = _optimizerStore.Load()?.Pending != true || await OptimizerBridge.RunAsync(new(true, []), progress);
            }
            catch (Exception ex) { LogOptimizer("Windows/NVIDIA undo: " + ex.Message); }
            try
            {
                if (_optimizerGame.Load()?.Pending == true)
                {
                    if (HasChanges) throw new InvalidOperationException("Apply or discard pending Graphics edits before restoring the Fortnite backup.");
                    await Task.Run(() => _optimizerGame.Undo());
                    gameRestored = true;
                    LogOptimizer("Fortnite configuration and original read-only state restored.");
                }
                gameOk = true;
            }
            catch (Exception ex) { LogOptimizer("Fortnite undo: " + ex.Message); }
            OptimizerProgressBar.Value = 100;
            OptimizerStatus.Text = systemOk && gameOk ? "Optimizer changes undone. Original values restored." : "Undo incomplete. See the log; recovery backup is retained.";
            LogOptimizer(OptimizerStatus.Text);
        }
        catch (Exception ex) { OptimizerStatus.Text = "Undo incomplete: " + ex.Message; LogOptimizer(OptimizerStatus.Text); }
        finally
        {
            _optimizerScanned = false;
            if (gameRestored) LoadFile();
            SetOptimizerBusy(false);
            SaveOptimizerLog();
        }
    }

    private FileStream AcquireOptimizerSession()
    {
        Directory.CreateDirectory(_optimizerStore.Folder);
        return new(Path.Combine(_optimizerStore.Folder, "session.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
    }
    private sealed class OptimizerUiProgress(MainWindow window, Action<OptimizerProgress> report) : IProgress<OptimizerProgress>
    {
        public void Report(OptimizerProgress value) => window.Dispatcher.Invoke(() => report(value));
    }
    private void SetOptimizerBusy(bool busy)
    {
        _optimizerBusy = busy;
        GraphicsNav.IsEnabled = QualityNav.IsEnabled = ChangesNav.IsEnabled = RecoveryNav.IsEnabled = !busy;
        AppearanceNav.IsEnabled = UpdatesNav.IsEnabled = ConnectionButton.IsEnabled = !busy;
        OptimizerOptions.IsEnabled = OptimizerLowestCheck.IsEnabled = !busy;
        HeaderRefreshButton.IsEnabled = !busy;
        RefreshUpdateAction();
        UpdateOptimizerButtons();
    }
    private void UpdateOptimizerButtons()
    {
        if (_optimizerStore is null) return;
        OptimizerScanButton.IsEnabled = !_optimizerBusy;
        bool pending = false;
        var errors = new List<string>();
        try { pending |= _optimizerStore.Load()?.Pending == true; }
        catch (Exception ex) { errors.Add("Windows/NVIDIA backup: " + ex.Message); }
        try { pending |= _optimizerGame.Load()?.Pending == true; }
        catch (Exception ex) { errors.Add("Fortnite backup: " + ex.Message); }
        OptimizerUndoButton.IsEnabled = !_optimizerBusy && pending;
        OptimizerRunButton.IsEnabled = !_optimizerBusy && !pending && errors.Count == 0 && _optimizerScanned &&
            (_optimizerSteps.Count > 0 || _optimizerGameChanges.Count > 0);
        OptimizerBackupText.Text = errors.Count > 0 ? string.Join(Environment.NewLine, errors) :
            pending ? "Recovery backup available. Undo before running again." : "No active optimizer backup.";
        OptimizerBackupText.ToolTip = _optimizerStore.Folder;
    }
    private void LogOptimizer(string message)
    {
        OptimizerLog.AppendText($"{DateTime.Now:T}  {message}{Environment.NewLine}");
        OptimizerLog.ScrollToEnd();
    }
    private void SaveOptimizerLog()
    {
        try { Directory.CreateDirectory(_optimizerStore.Folder); File.WriteAllText(Path.Combine(_optimizerStore.Folder, "last-run.log"), OptimizerLog.Text); }
        catch (Exception ex) { OptimizerStatus.Text += " Log could not be saved: " + ex.Message; }
    }
}
