using System.IO;
using FortniteCinematicSettings.Services;

internal static partial class Program
{
    private static void TestProtectedBackups(string temp)
    {
        var ini = new IniSettingsService(() => false);
        var presets = SettingsCatalog.CreatePresets();
        Check(presets.Count(p => p.RequiresReadOnly) == 2, "Only two presets require locking");
        foreach (var preset in presets)
        {
            string path = Path.Combine(temp, preset.Name + ".ini");
            File.WriteAllText(path, Fixture());
            var settings = SettingsCatalog.CreateQualitySettings();
            foreach (var setting in settings) setting.Value = preset.Values[setting.Key];
            string original = ini.Fingerprint(path);
            string firstBackup = ini.Apply(path, settings, preset.Nanite, preset.RayTracing, false);
            Check(ini.Fingerprint(firstBackup) == original, "Preset original backup: " + preset.Name);
            Check(ini.IsReadOnly(path) == preset.RequiresReadOnly, "Enforced preset protection: " + preset.Name);
            if (!preset.RequiresReadOnly) continue;
            string protectedHash = ini.Fingerprint(path);
            Check(IniSettingsService.ProtectedPreset(ini.ReadValues(path))?.Name == preset.Name, "Recognize protected values on disk");
            bool rejected = false;
            try { ini.Unlock(path, protectedHash); } catch (InvalidOperationException) { rejected = true; }
            Check(rejected && ini.IsReadOnly(path), "Recovery cannot directly unlock protected values");
            ini.SetReadOnly(path, false);
            ini.ApplyChanges(path, [], false, protectedHash);
            Check(ini.IsReadOnly(path) && ini.Fingerprint(path) == protectedHash, "Protection-only save enforces read-only without rewriting bytes");
            ini.RestoreBackup(path, firstBackup, protectedHash, original);
            Check(!ini.IsReadOnly(path) && ini.Fingerprint(path) == original, "Restore selected earlier backup as writable");
            string protectedBackup = ini.FindLatestBackup(path)!;
            Check(ini.Fingerprint(protectedBackup) == protectedHash, "Current copy preserved before restoring");
            ini.RestoreLatestBackup(path);
            Check(ini.IsReadOnly(path) && ini.Fingerprint(path) == protectedHash, "Restoring a protected backup stays read-only");

            void RejectRestore(string backup, string expectedFile, string expectedBackup, string reason)
            {
                int count = ini.FindBackups(path).Count;
                bool refused = false;
                try { ini.RestoreBackup(path, backup, expectedFile, expectedBackup); }
                catch (InvalidOperationException) { refused = true; }
                Check(refused && ini.FindBackups(path).Count == count && ini.Fingerprint(path) == protectedHash &&
                    ini.IsReadOnly(path), "Conflicting restore blocked: " + reason);
            }
            RejectRestore(firstBackup, original, original, "destination changed");
            RejectRestore(firstBackup, protectedHash, protectedHash, "source changed");
            RejectRestore(Path.Combine(temp, "High.ini"), protectedHash, original, "wrong file");
            File.WriteAllBytes(firstBackup, []);
            RejectRestore(firstBackup, protectedHash, ini.Fingerprint(firstBackup), "empty backup");
            var legacy = Path.Combine(temp, $"{preset.Name}.biomeforge-backup-12345.ini");
            File.WriteAllText(legacy, Fixture());
            Check(ini.FindBackups(path).Contains(legacy), "Legacy backup found");
            ini.RestoreBackup(path, legacy, protectedHash, original);
            Check(ini.Fingerprint(path) == original && !ini.IsReadOnly(path), "Legacy restore valid");
        }
    }
}
