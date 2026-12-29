using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace FortniteCinematicSettings.Services.Optimizer;

public sealed class WindowsOptimizerSystem : IOptimizerSystem
{
    public static readonly Guid HighPerformance = new("8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c");

    // Reuse the read-only driver session only within one preview; writes always re-read live state.
    public static void PreviewAll(Action<string, OptimizerStep?, bool, string?> report)
    {
        var system = new WindowsOptimizerSystem();
        NvidiaProfile? driver = null;
        try
        {
            foreach (var action in OptimizerCatalog.Actions)
            {
                string id = action.Id;
                OptimizerStep step;
                try
                {
                    var before = id.StartsWith("nvidia.", StringComparison.Ordinal)
                        ? (driver ??= new NvidiaProfile()).Read(id) : system.Read(id);
                    var after = system.Desired(id, before);
                    step = new(id, before, after);
                }
                catch (Exception ex) { report(id, null, false, ex.Message); continue; }
                report(id, step, system.IsDesired(id, step.Before, step.After), null);
            }
        }
        finally { driver?.Dispose(); }
    }

    public OptimizerState Read(string id)
    {
        OptimizerCatalog.Get(id);
        if (id.StartsWith("nvidia.")) { using var driver = new NvidiaProfile(); return driver.Read(id); }
        if (id == "power")
        {
            Check(PowerGetActiveScheme(0, out nint ptr));
            try
            {
                Guid guid = Marshal.PtrToStructure<Guid>(ptr);
                return new(guid.ToString(), PowerName(guid));
            }
            finally { LocalFree(ptr); }
        }
        using var manager = OpenSCManager(null, null, 1);
        if (manager.IsInvalid) throw new Win32Exception();
        using var service = OpenService(manager, ServiceName(id), 4);
        if (service.IsInvalid) throw new Win32Exception(Marshal.GetLastWin32Error(), "Service unavailable: " + ServiceName(id));
        return ServiceState(service);
    }

    public OptimizerState Desired(string id, OptimizerState before)
    {
        OptimizerCatalog.Get(id);
        if (id.StartsWith("nvidia.")) return NvidiaProfile.Desired(id, before);
        if (id == "power")
        {
            if (before.Value != HighPerformance.ToString() &&
                before.Value != "381b4222-f694-41f0-9685-ff5bb260df2e" &&
                before.Value != "a1841308-3541-4fab-bc81-f71556f20b4a")
                throw new InvalidOperationException("A custom or advanced power plan is active; preserved.");
            if (!GetSystemPowerStatus(out var power) || power.ACLineStatus != 1)
                throw new InvalidOperationException("Connect AC power to select High Performance.");
            if (!PowerSchemes().Contains(HighPerformance))
                throw new InvalidOperationException("High Performance is not exposed on this PC. Its existing power policy is preserved.");
            return new(HighPerformance.ToString(), "High Performance");
        }
        return new("Stopped", "Stopped; startup type unchanged");
    }

    public bool IsDesired(string id, OptimizerState before, OptimizerState desired) => id.StartsWith("nvidia.")
        ? NvidiaProfile.IsDesired(before, desired) : before.Value == desired.Value;

    public void Write(string id, OptimizerState value)
    {
        OptimizerCatalog.Get(id);
        if (id.StartsWith("nvidia.")) { using var driver = new NvidiaProfile(); driver.Write(id, value); return; }
        if (id == "power")
        {
            Guid guid = Guid.Parse(value.Value);
            if (!PowerSchemes().Contains(guid)) throw new InvalidOperationException("The saved power plan no longer exists.");
            Check(PowerSetActiveScheme(0, ref guid));
            return;
        }
        if (value.Value is not ("Stopped" or "Running")) throw new InvalidOperationException("Invalid saved service state.");
        using var manager = OpenSCManager(null, null, 1);
        if (manager.IsInvalid) throw new Win32Exception();
        using var service = OpenService(manager, ServiceName(id), 4 | 16 | 32);
        if (service.IsInvalid) throw new Win32Exception();
        if (ServiceState(service).Value == value.Value) return;
        bool success = value.Value == "Stopped" ? ControlService(service, 1, out _) : StartService(service, 0, 0);
        if (!success) throw new Win32Exception();
        var until = DateTime.UtcNow.AddSeconds(15);
        while (DateTime.UtcNow < until)
        {
            if (!QueryServiceStatus(service, out var status)) throw new Win32Exception();
            if (status.CurrentState == (value.Value == "Stopped" ? 1u : 4u)) return;
            Thread.Sleep(150);
        }
        throw new TimeoutException("The service did not finish changing state. Its backup has been retained.");
    }

    private static string ServiceName(string id) => id switch
    {
        "service.maps" => "MapsBroker",
        "service.sysmain" => "SysMain",
        _ => throw new InvalidOperationException("Service is outside the optimizer allowlist.")
    };

    private static OptimizerState ServiceState(ServiceHandle service)
    {
        if (!QueryServiceStatus(service, out var status)) throw new Win32Exception();
        return status.CurrentState switch
        {
            1 => new("Stopped", "Stopped"),
            4 => new("Running", "Running"),
            _ => throw new InvalidOperationException("Service is paused or transitioning; retry when it is stable.")
        };
    }

    private static IReadOnlyList<Guid> PowerSchemes()
    {
        var result = new List<Guid>();
        for (uint index = 0; index < 256; index++)
        {
            uint size = 16;
            uint error = PowerEnumerate(0, 0, 0, 16, index, out Guid guid, ref size);
            if (error == 259) break;
            Check(error);
            result.Add(guid);
        }
        return result;
    }

    private static string PowerName(Guid guid)
    {
        uint size = 1024;
        var buffer = new byte[size];
        return PowerReadFriendlyName(0, ref guid, 0, 0, buffer, ref size) == 0
            ? System.Text.Encoding.Unicode.GetString(buffer, 0, (int)size).TrimEnd('\0')
            : guid.ToString();
    }
    private static void Check(uint code) { if (code != 0) throw new Win32Exception((int)code); }

    [StructLayout(LayoutKind.Sequential)]
    private struct ServiceStatus { public uint Type, CurrentState, Controls, Win32Exit, SpecificExit, CheckPoint, WaitHint; }
    [StructLayout(LayoutKind.Sequential)]
    private struct PowerStatus { public byte ACLineStatus, BatteryFlag, BatteryPercent, Reserved; public uint LifeTime, FullLifeTime; }
    private sealed class ServiceHandle : SafeHandleZeroOrMinusOneIsInvalid
    {
        public ServiceHandle() : base(true) { }
        protected override bool ReleaseHandle() => CloseServiceHandle(handle);
    }
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern ServiceHandle OpenSCManager(string? machine, string? database, uint access);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern ServiceHandle OpenService(ServiceHandle manager, string name, uint access);
    [DllImport("advapi32.dll", SetLastError = true)] private static extern bool QueryServiceStatus(ServiceHandle service, out ServiceStatus status);
    [DllImport("advapi32.dll", SetLastError = true)] private static extern bool ControlService(ServiceHandle service, uint control, out ServiceStatus status);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern bool StartService(ServiceHandle service, uint count, nint args);
    [DllImport("advapi32.dll")] private static extern bool CloseServiceHandle(nint handle);
    [DllImport("powrprof.dll")] private static extern uint PowerGetActiveScheme(nint root, out nint guid);
    [DllImport("powrprof.dll")] private static extern uint PowerSetActiveScheme(nint root, ref Guid guid);
    [DllImport("powrprof.dll")] private static extern uint PowerEnumerate(nint root, nint scheme, nint subgroup, uint access, uint index, out Guid buffer, ref uint size);
    [DllImport("powrprof.dll")] private static extern uint PowerReadFriendlyName(nint root, ref Guid scheme, nint subgroup, nint setting, byte[] buffer, ref uint size);
    [DllImport("kernel32.dll")] private static extern nint LocalFree(nint ptr);
    [DllImport("kernel32.dll")] private static extern bool GetSystemPowerStatus(out PowerStatus status);
}
