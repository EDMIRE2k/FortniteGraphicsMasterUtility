using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using FortniteCinematicSettings.Models;
using FortniteCinematicSettings.Services;
using FortniteCinematicSettings.Services.Optimizer;

internal static class OptimizerTests
{
    private static int _count;
    private static void Check(bool value, string message)
    {
        if (!value) throw new InvalidOperationException("FAIL optimizer: " + message);
        _count++;
    }
    private static void Reject(Action action, string message)
    {
        bool rejected = false;
        try { action(); } catch (InvalidOperationException) { rejected = true; }
        Check(rejected, message);
    }
    private static OptimizerState State(string value) => new(value, value);

    public static int Run(string root)
    {
        _count = 0;
        Check(OptimizerCatalog.Actions.Count == 5, "narrow action allowlist");
        Check(!OptimizerCatalog.Get("service.sysmain").DefaultSelected, "SysMain opt-in");
        Check(!OptimizerCatalog.Get("nvidia.texture").DefaultSelected, "filtering opt-in");
        Reject(() => OptimizerCatalog.Get("service.XblAuthManager"), "Xbox excluded");
        Reject(() => OptimizerCatalog.Get("service.InstallService"), "Store excluded");
        Reject(() => OptimizerCatalog.Get("service.BcastDVRUserService"), "Game Bar excluded");
        Reject(() => OptimizerCatalog.Get("service.WinDefend"), "Defender excluded");
        Reject(() => OptimizerCatalog.Get("service.wuauserv"), "Update excluded");
        foreach (var (name, size) in new[] { ("NvSetting", 12320), ("NvApplication", 12296), ("NvProfile", 4116) })
            Check(Marshal.SizeOf(typeof(NvidiaProfile).GetNestedType(name, BindingFlags.NonPublic)!) == size, "NVAPI ABI " + name);

        var store = new OptimizerStore(Path.Combine(root, "optimizer-roundtrip"));
        var fake = new FakeSystem();
        var engine = new OptimizerEngine(fake, store);
        var request = Plan(fake, "power", "service.maps", "nvidia.power");
        var log = new List<OptimizerProgress>();
        fake.BeforeWrite = () => Check(store.Load()?.Entries.Count == 3, "all originals persisted before each mutation");
        Check(engine.Execute(request, log.Add), "apply success");
        Check(store.Load()?.Pending == true, "backup pending after apply");
        Check(log.Last() is { Done: true, Success: true, Percent: 100 }, "progress finishes");
        Check(log.Any(p => p.Message.Contains("before-power -> after-power")), "exact change logged");
        string originalBackup = File.ReadAllText(store.BackupPath);
        Reject(() => engine.Execute(request, log.Add), "second apply blocked");
        Check(File.ReadAllText(store.BackupPath) == originalBackup, "backup not overwritten");
        Check(engine.Execute(new(true, []), log.Add), "undo success");
        Check(fake.Values.All(p => p.Value == "before-" + p.Key), "all original settings restored");
        Check(store.Load()?.Pending == false, "undo clears pending state");
        Check(fake.Writes.TakeLast(3).Select(x => x.Id).SequenceEqual(new[] { "nvidia.power", "service.maps", "power" }), "undo reverse order");
        int writes = fake.Writes.Count;
        Check(engine.Execute(new(true, []), log.Add) && fake.Writes.Count == writes, "repeat undo no-op");

        var staleStore = new OptimizerStore(Path.Combine(root, "optimizer-stale"));
        var stale = new FakeSystem();
        var stalePlan = Plan(stale, "power", "service.maps");
        stale.Values["service.maps"] = "external";
        Reject(() => new OptimizerEngine(stale, staleStore).Execute(stalePlan, log.Add), "stale scan rejected");
        Check(stale.Writes.Count == 0 && !File.Exists(staleStore.BackupPath), "stale preview no writes");
        var tampered = Plan(stale, "power");
        tampered.Steps[0] = tampered.Steps[0] with { After = State("unapproved target") };
        Reject(() => new OptimizerEngine(stale, staleStore).Execute(tampered, log.Add), "target recomputed instead of trusting request");
        Check(stale.Writes.Count == 0, "tampered plan never writes");
        Reject(() => engine.Execute(new(false, [request.Steps[0], request.Steps[0]]), log.Add), "duplicate action rejected");
        Reject(() => engine.Execute(new(false, [new("service.XblAuthManager", State("x"), State("y"))]), log.Add), "unlisted action rejected");

        foreach (bool failAfterWrite in new[] { false, true })
        {
            var brokenStore = new OptimizerStore(Path.Combine(root, "optimizer-failure-" + failAfterWrite));
            var broken = new FakeSystem { FailAt = 2, FailAfterWrite = failAfterWrite };
            var brokenEngine = new OptimizerEngine(broken, brokenStore);
            Check(!brokenEngine.Execute(Plan(broken, "power", "service.maps", "nvidia.power"), log.Add), "failure reported");
            Check(broken.Values.All(p => p.Value == "before-" + p.Key), "partial failure rolled back");
            Check(brokenStore.Load()?.Pending == false, "rollback verified and persisted");
        }

        var conflictStore = new OptimizerStore(Path.Combine(root, "optimizer-conflict"));
        var conflict = new FakeSystem();
        var conflictEngine = new OptimizerEngine(conflict, conflictStore);
        Check(conflictEngine.Execute(Plan(conflict, "power", "nvidia.power"), log.Add), "conflict setup");
        conflict.Values["power"] = "external-plan";
        Check(!conflictEngine.Execute(new(true, []), log.Add), "undo conflict reported");
        Check(conflict.Values["power"] == "external-plan", "external setting untouched");
        Check(conflict.Values["nvidia.power"] == "before-nvidia.power", "independent undo continues");
        Check(conflictStore.Load()?.Pending == true, "conflict recovery retained");
        conflict.Values["power"] = "after-power";
        Check(conflictEngine.Execute(new(true, []), log.Add), "undo retry succeeds");

        var interruptedStore = new OptimizerStore(Path.Combine(root, "optimizer-interrupted"));
        var interrupted = new FakeSystem();
        var interruptedPlan = Plan(interrupted, "power", "service.maps");
        interruptedStore.Save(new() { Entries = interruptedPlan.Steps.Select(s => new OptimizerEntry { Step = s }).ToList() });
        interrupted.Values["power"] = "after-power";
        Check(new OptimizerEngine(interrupted, interruptedStore).Execute(new(true, []), log.Add), "prepared journal recovers interrupted write");
        Check(interrupted.Values["power"] == "before-power", "interrupted state restored");
        using (var held = interruptedStore.Lock())
        {
            bool locked = false;
            try { new OptimizerEngine(interrupted, interruptedStore).Execute(new(true, []), log.Add); }
            catch (IOException) { locked = true; }
            Check(locked, "parallel optimizer runs locked out");
        }

        var retryStore = new OptimizerStore(Path.Combine(root, "optimizer-retry"));
        var retry = new FakeSystem { FailAt = 2 };
        var retryEngine = new OptimizerEngine(retry, retryStore);
        Check(retryEngine.Execute(Plan(retry, "power"), log.Add), "retry setup");
        Check(!retryEngine.Execute(new(true, []), log.Add) && retryStore.Load()?.Pending == true, "failed undo retains backup");
        Check(retryEngine.Execute(new(true, []), log.Add) && retryStore.Load()?.Pending == false, "failed undo retry succeeds");

        var noOpStore = new OptimizerStore(Path.Combine(root, "optimizer-noop"));
        var noOp = new FakeSystem();
        noOp.Values["power"] = "after-power";
        Check(new OptimizerEngine(noOp, noOpStore).Execute(Plan(noOp, "power"), log.Add), "already desired succeeds");
        Check(noOp.Writes.Count == 0 && !File.Exists(noOpStore.BackupPath), "no-op creates no backup or mutations");
        var inherited = State("{\"Profile\":\"Fortnite\",\"Value\":1,\"OwnOverride\":false}");
        Check(NvidiaProfile.IsDesired(inherited, NvidiaProfile.Desired("nvidia.power", inherited)), "inherited target does not need override");
        Reject(() => NvidiaProfile.Desired("nvidia.unknown", inherited), "NVIDIA action allowlist");
        Reject(() => NvidiaProfile.Desired("nvidia.power", State("{\"Profile\":\"Fortnite\",\"Value\":99,\"OwnOverride\":true}")), "non-restorable NVIDIA override rejected before changes");

        TestGame(root);
        return _count;
    }

    private static void TestGame(string root)
    {
        var ini = new IniSettingsService(() => false);
        var game = new OptimizerGameSettings(Path.Combine(root, "optional-game"), ini);
        string path = Path.Combine(root, "OptimizerGame.ini");
        string text = SettingsCatalog.MainSection + "\r\nbUseNanite=True\r\nbRayTracing=True\r\nDesiredGlobalIlluminationQuality=5\r\n" +
            SettingsCatalog.ScalabilitySection + "\r\nsg.TextureQuality=5\r\nsg.ResolutionQuality=71\r\n" +
            "[D3DRHIPreference]\r\nPreferredRHI=dx12\r\nPreferredFeatureLevel=sm6\r\n[Other]\r\nValue=preserved\r\n";
        File.WriteAllText(path, text, new UTF8Encoding(true));
        byte[] original = File.ReadAllBytes(path);
        ini.SetReadOnly(path, true);
        var plan = game.Preview(path);
        var running = new OptimizerGameSettings(Path.Combine(root, "running-game"), new IniSettingsService(() => true));
        Reject(() => running.Apply(path, ini.Fingerprint(path), plan), "running game protection");
        Check(running.Load() is null, "running game creates no backup or writes");
        Check(plan.Count(c => c.After == "0") == SettingsCatalog.CreateQualitySettings().Count, "all exposed numeric qualities zero");
        Check(plan.Single(c => c.Key == "PreferredFeatureLevel").After == "es31", "opt-in performance renderer");
        Check(plan.Single(c => c.Key == "bUseNanite").After == "False", "opt-in Nanite off");
        Check(plan.Single(c => c.Key == "bRayTracing").After == "False", "opt-in ray tracing off");
        Check(File.ReadAllBytes(path).SequenceEqual(original) && game.Load() is null, "preview cannot edit game or create backup");
        game.Apply(path, ini.Fingerprint(path), plan);
        Check(ini.IsReadOnly(path), "optional apply preserves lock");
        Check(game.Load()?.Contents.SequenceEqual(original) == true, "optional backup exact");
        Check(ini.ReadRenderingMode(path) == RenderingMode.Performance, "optional apply renderer");
        Check(File.ReadAllText(path).Contains("sg.ResolutionQuality=71"), "resolution unchanged");
        Check(File.ReadAllText(path).Contains("Value=preserved"), "unrelated config unchanged");
        Reject(() => game.Apply(path, ini.Fingerprint(path), plan), "optional backup not replaced");
        game.Undo();
        Check(File.ReadAllBytes(path).SequenceEqual(original) && ini.IsReadOnly(path), "optional undo exact bytes and original lock");
        Check(game.Load()?.Pending == false, "optional undo clears pending");
        ini.SetReadOnly(path, false);
        game.Apply(path, ini.Fingerprint(path), plan);
        Check(!ini.IsReadOnly(path), "unlocked stays unlocked");
        File.AppendAllText(path, "; external edit\r\n");
        Reject(game.Undo, "optional undo rejects external edits");
        Check(File.ReadAllText(path).EndsWith("; external edit\r\n") && game.Load()?.Pending == true, "external edit and recovery retained");
        var fresh = new OptimizerGameSettings(Path.Combine(root, "stale-game"), ini);
        Reject(() => fresh.Apply(path, "stale hash", fresh.Preview(path)), "optional stale preview rejected");
        Check(fresh.Load() is null, "stale game request creates no backup");
    }

    public static void Probe()
    {
        Console.WriteLine("Read-only native probe. No system or game writes.");
        var system = new WindowsOptimizerSystem();
        foreach (var action in OptimizerCatalog.Actions)
        {
            try
            {
                var before = system.Read(action.Id);
                Console.WriteLine(action.Id + " current: " + before.Display);
                Console.WriteLine("  proposed: " + system.Desired(action.Id, before).Display);
            }
            catch (Exception ex) { Console.WriteLine(action.Id + " skipped: " + ex.Message); }
        }
    }
    private static OptimizerRequest Plan(FakeSystem system, params string[] ids) => new(false,
        ids.Select(id => new OptimizerStep(id, system.Read(id), system.Desired(id, system.Read(id)))).ToList());
    private sealed class FakeSystem : IOptimizerSystem
    {
        public Dictionary<string, string> Values { get; } = OptimizerCatalog.Actions.ToDictionary(a => a.Id, a => "before-" + a.Id);
        public List<(string Id, string Value)> Writes { get; } = [];
        public Action? BeforeWrite { get; set; }
        public int FailAt { get; init; }
        public bool FailAfterWrite { get; init; }
        public OptimizerState Read(string id) => State(Values[id]);
        public OptimizerState Desired(string id, OptimizerState before) => State("after-" + id);
        public bool IsDesired(string id, OptimizerState before, OptimizerState after) => before.Value == after.Value;
        public void Write(string id, OptimizerState value)
        {
            BeforeWrite?.Invoke();
            Writes.Add((id, value.Value));
            bool fail = Writes.Count == FailAt;
            if (fail && !FailAfterWrite) throw new IOException("Simulated write failure");
            Values[id] = value.Value;
            if (fail) throw new IOException("Simulated post-write interruption");
        }
    }
}
