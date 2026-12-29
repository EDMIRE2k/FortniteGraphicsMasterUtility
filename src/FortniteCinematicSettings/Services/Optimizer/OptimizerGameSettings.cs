using System.IO;
using System.Security.Cryptography;
using System.Text.Json;

namespace FortniteCinematicSettings.Services.Optimizer;

public sealed class OptimizerGameBackup
{
    public required string Path { get; init; }
    public required byte[] Contents { get; init; }
    public required string BeforeHash { get; init; }
    public required string AfterHash { get; init; }
    public bool ReadOnly { get; init; }
    public bool Pending { get; set; } = true;
}

public sealed class OptimizerGameSettings(string folder, IniSettingsService? ini = null)
{
    private readonly IniSettingsService _ini = ini ?? new();
    private string Snapshot => Path.Combine(folder, "optional-fortnite-backup.json");
    public OptimizerGameBackup? Load()
    {
        if (!File.Exists(Snapshot)) return null;
        if (new FileInfo(Snapshot).Length > 16 * 1024 * 1024) throw new IOException("Fortnite backup is too large.");
        var backup = JsonSerializer.Deserialize<OptimizerGameBackup>(File.ReadAllText(Snapshot)) ?? throw new IOException("Invalid Fortnite optimizer backup.");
        if (Hash(backup.Contents) != backup.BeforeHash) throw new IOException("Fortnite optimizer backup failed its integrity check.");
        return backup;
    }
    public IReadOnlyList<SettingChange> Preview(string path)
    {
        if (!File.Exists(path)) throw new FileNotFoundException("Choose an existing Fortnite configuration before selecting lowest settings.");
        var settings = SettingsCatalog.CreateQualitySettings();
        foreach (var setting in settings) setting.Value = 0;
        var current = _ini.ReadValues(path);
        var plan = _ini.CreatePlan(current, settings, false, false, null, false).ToList();
        foreach (var pair in new[] { ("PreferredRHI", "dx12"), ("PreferredFeatureLevel", "es31") })
        {
            string before = current.GetValueOrDefault(IniSettingsService.Address(IniSettingsService.RendererSection, pair.Item1), "(not set)");
            if (!before.Equals(pair.Item2, StringComparison.OrdinalIgnoreCase))
                plan.Add(new(IniSettingsService.RendererSection, pair.Item1, before, pair.Item2));
        }
        return plan;
    }
    public void Apply(string path, string expectedHash, IReadOnlyList<SettingChange> changes)
    {
        if (Load()?.Pending == true) throw new InvalidOperationException("Undo the previous optional Fortnite change first.");
        if (_ini.IsFortniteRunning()) throw new InvalidOperationException("Close Fortnite before changing its settings.");
        if (_ini.Fingerprint(path) != expectedHash) throw new InvalidOperationException("Fortnite settings changed after the preview. Scan again.");
        if (changes.Count == 0) return;
        byte[] original = File.ReadAllBytes(path);
        var backup = new OptimizerGameBackup
        {
            Path = path, Contents = original, BeforeHash = Hash(original),
            AfterHash = Hash(IniSettingsService.BuildUpdatedBytes(original, changes)), ReadOnly = _ini.IsReadOnly(path)
        };
        OptimizerStore.WriteJson(Snapshot, backup);
        _ini.ApplyChanges(path, changes, backup.ReadOnly, expectedHash);
        if (_ini.Fingerprint(path) != backup.AfterHash) throw new IOException("Fortnite write could not be verified. Backup retained.");
    }
    public void Undo()
    {
        var backup = Load();
        if (backup?.Pending != true) return;
        if (_ini.IsFortniteRunning()) throw new InvalidOperationException("Close Fortnite before restoring its configuration.");
        string current = _ini.Fingerprint(backup.Path);
        if (current != backup.BeforeHash)
        {
            if (current != backup.AfterHash) throw new InvalidOperationException("Fortnite settings changed outside the optimizer; left untouched. Backup retained.");
            _ini.RestoreExact(backup.Path, backup.Contents, backup.ReadOnly, backup.AfterHash);
        }
        else _ini.SetReadOnly(backup.Path, backup.ReadOnly);
        backup.Pending = false;
        OptimizerStore.WriteJson(Snapshot, backup);
    }
    private static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));
}
