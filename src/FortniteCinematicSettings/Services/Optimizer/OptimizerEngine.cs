using System.IO;
using System.Security.Principal;
using System.Text.Json;

namespace FortniteCinematicSettings.Services.Optimizer;

public sealed class OptimizerEntry
{
    public required OptimizerStep Step { get; init; }
    public string Status { get; set; } = "Prepared";
}

public sealed class OptimizerBackup
{
    public int Version { get; set; } = 1;
    public string Machine { get; set; } = Environment.MachineName;
    public string User { get; set; } = WindowsIdentity.GetCurrent().User!.Value;
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
    public List<OptimizerEntry> Entries { get; set; } = [];
    public bool Pending => Entries.Any(x => x.Status != "Restored");
}

public sealed class OptimizerStore
{
    public static string DefaultFolder => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FortniteGraphicsMasterUtility", "Optimizer");
    public string Folder { get; }
    public string BackupPath => Path.Combine(Folder, "windows-nvidia-backup.json");
    public OptimizerStore(string? folder = null) => Folder = folder ?? DefaultFolder;
    public OptimizerBackup? Load()
    {
        if (!File.Exists(BackupPath)) return null;
        if (new FileInfo(BackupPath).Length > 128 * 1024) throw new IOException("Optimizer backup is too large.");
        var backup = JsonSerializer.Deserialize<OptimizerBackup>(File.ReadAllText(BackupPath))
            ?? throw new IOException("Cannot read optimizer backup.");
        if (backup.Version != 1 || backup.Machine != Environment.MachineName ||
            backup.User != WindowsIdentity.GetCurrent().User!.Value ||
            backup.Entries is null || backup.Entries.Count > OptimizerCatalog.Actions.Count)
            throw new IOException("This optimizer backup is not valid for this Windows account and PC.");
        foreach (var entry in backup.Entries)
        {
            if (entry?.Step?.Before is null || entry.Step.After is null ||
                entry.Status is not ("Prepared" or "Applied" or "Restored" or "Needs undo"))
                throw new IOException("Invalid optimizer backup entry.");
            OptimizerCatalog.Get(entry.Step.Id);
        }
        if (backup.Entries.Select(x => x.Step.Id).Distinct().Count() != backup.Entries.Count)
            throw new IOException("Duplicate optimizer backup entries.");
        return backup;
    }
    public void Save(OptimizerBackup backup) => WriteJson(BackupPath, backup);
    public static void WriteJson<T>(string path, T data)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
                JsonSerializer.Serialize(stream, data, new JsonSerializerOptions { WriteIndented = true });
            File.Move(temp, path, true);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
    public FileStream Lock()
    {
        Directory.CreateDirectory(Folder);
        return new FileStream(Path.Combine(Folder, "optimizer.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
    }
}

public sealed class OptimizerEngine(IOptimizerSystem system, OptimizerStore store)
{
    public bool Execute(OptimizerRequest request, Action<OptimizerProgress> report)
    {
        using var exclusive = store.Lock();
        if (request.Undo)
        {
            var previous = store.Load();
            if (previous is null || !previous.Pending) { report(new(100, "No Windows or NVIDIA changes to undo.", true, true)); return true; }
            bool restored = Restore(previous, report);
            report(new(100, restored ? "Windows and NVIDIA settings restored." : "Undo incomplete. Conflicts or unavailable settings remain in the backup.", true, restored));
            return restored;
        }
        if (store.Load()?.Pending == true) throw new InvalidOperationException("Undo the existing optimizer backup before applying a new run.");
        if (request.Steps is null || request.Steps.Any(x => x?.Before is null || x.After is null) ||
            request.Steps.Count > OptimizerCatalog.Actions.Count || request.Steps.Select(x => x.Id).Distinct().Count() != request.Steps.Count)
            throw new InvalidOperationException("Invalid optimizer plan.");
        var backup = new OptimizerBackup();
        // Validate the full preview and persist every original before the first write.
        foreach (var step in request.Steps)
        {
            OptimizerCatalog.Get(step.Id);
            var current = system.Read(step.Id);
            var desired = system.Desired(step.Id, current);
            if (current.Value != step.Before.Value || desired.Value != step.After.Value)
                throw new InvalidOperationException("Settings changed since the scan. Scan again before optimizing.");
            if (!system.IsDesired(step.Id, current, desired)) backup.Entries.Add(new() { Step = step });
        }
        if (backup.Entries.Count == 0) { report(new(100, "Selected settings are already applied.", true, true)); return true; }
        store.Save(backup);
        report(new(0, "Original Windows and NVIDIA values backed up."));
        try
        {
            for (int i = 0; i < backup.Entries.Count; i++)
            {
                var entry = backup.Entries[i];
                var action = OptimizerCatalog.Get(entry.Step.Id);
                report(new(i * 100 / backup.Entries.Count, $"{action.Name}: {entry.Step.Before.Display} -> {entry.Step.After.Display}"));
                if (system.Read(entry.Step.Id).Value != entry.Step.Before.Value)
                    throw new InvalidOperationException(action.Name + " changed during the operation.");
                system.Write(entry.Step.Id, entry.Step.After);
                if (system.Read(entry.Step.Id).Value != entry.Step.After.Value)
                    throw new InvalidOperationException(action.Name + " did not retain the requested value.");
                entry.Status = "Applied";
                store.Save(backup);
                report(new((i + 1) * 100 / backup.Entries.Count, action.Name + ": applied and verified."));
            }
            report(new(100, "Selected Windows and NVIDIA changes applied. Backup retained for undo.", true, true));
            return true;
        }
        catch (Exception ex)
        {
            report(new(0, "Apply stopped: " + ex.Message + " Restoring this run..."));
            bool restored = Restore(backup, report);
            report(new(100, restored ? "Apply failed; this run was rolled back." : "Apply failed; some changes still need undo. Backup retained.", true, false));
            return false;
        }
    }

    private bool Restore(OptimizerBackup backup, Action<OptimizerProgress> report)
    {
        int completed = 0;
        foreach (var entry in backup.Entries.AsEnumerable().Reverse())
        {
            if (entry.Status == "Restored") { completed++; continue; }
            string name = OptimizerCatalog.Get(entry.Step.Id).Name;
            try
            {
                var current = system.Read(entry.Step.Id);
                if (current.Value != entry.Step.Before.Value)
                {
                    if (current.Value != entry.Step.After.Value)
                        throw new InvalidOperationException("Changed outside the optimizer; left untouched.");
                    system.Write(entry.Step.Id, entry.Step.Before);
                    if (system.Read(entry.Step.Id).Value != entry.Step.Before.Value)
                        throw new InvalidOperationException("Original value could not be verified.");
                }
                entry.Status = "Restored";
                report(new(++completed * 100 / backup.Entries.Count, name + ": original value restored."));
            }
            catch (Exception ex)
            {
                entry.Status = "Needs undo";
                report(new(++completed * 100 / backup.Entries.Count, name + ": " + ex.Message));
            }
            store.Save(backup);
        }
        return !backup.Pending;
    }
}
