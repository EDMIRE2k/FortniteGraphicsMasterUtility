using System.Buffers.Binary;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace FortniteCinematicSettings.Services.Optimizer;

// Thin binding to NVIDIA's public DRS ABI. No Inspector executable or global profile edits.
public sealed class NvidiaProfile : IDisposable
{
    private sealed record State(string Profile, uint Value, bool OwnOverride);
    private nint _library, _session, _profile;
    private readonly QueryInterface _query;
    private string _name = "";

    public NvidiaProfile()
    {
        try
        {
            _library = NativeLibrary.Load(Path.Combine(Environment.SystemDirectory, "nvapi64.dll"));
            _query = Marshal.GetDelegateForFunctionPointer<QueryInterface>(NativeLibrary.GetExport(_library, "nvapi_QueryInterface"));
            Check(Function<Simple>(0x0150e828)());
            Check(Function<CreateSession>(0x0694d52e)(out _session));
            Check(Function<SessionCall>(0x375dbd6b)(_session));
            var app = new NvApplication { Version = (uint)Marshal.SizeOf<NvApplication>() | 0x10000, AppName = "", FriendlyName = "", Launcher = "" };
            Check(Function<FindApplication>(0xeee566b2)(_session, "FortniteClient-Win64-Shipping.exe", out _profile, ref app));
            var profile = new NvProfile { Version = (uint)Marshal.SizeOf<NvProfile>() | 0x10000, Name = "" };
            Check(Function<GetProfile>(0x61cd6fd6)(_session, _profile, ref profile));
            _name = profile.Name;
            if (profile.IsPredefined != 1 || !_name.Contains("Fortnite", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Fortnite uses a custom/shared NVIDIA profile. It is left unchanged.");
        }
        catch (Exception ex)
        {
            Dispose();
            throw new InvalidOperationException("NVIDIA Fortnite profile unavailable: " + ex.Message, ex);
        }
    }

    public OptimizerState Read(string id)
    {
        var setting = NewSetting(SettingId(id));
        Check(Function<GetSetting>(0x73bf8338)(_session, _profile, setting.Id, ref setting));
        if (setting.Type != 0) throw new InvalidOperationException("The driver returned an unsupported setting type.");
        var state = new State(_name, BinaryPrimitives.ReadUInt32LittleEndian(setting.Current), setting.Location == 0 && setting.IsCurrentPredefined == 0);
        return new(JsonSerializer.Serialize(state), $"{_name}: {ValueName(id, state.Value)}{(state.OwnOverride ? " (override)" : " (inherited/default)")}");
    }
    public static OptimizerState Desired(string id, OptimizerState before)
    {
        SettingId(id);
        var original = Decode(before);
        if (original.OwnOverride) ValidateValue(id, original.Value);
        var state = original with { Value = id == "nvidia.power" ? 1u : 20u, OwnOverride = true };
        return new(JsonSerializer.Serialize(state), $"{state.Profile}: {ValueName(id, state.Value)} (override)");
    }
    public static bool IsDesired(OptimizerState before, OptimizerState after) => Decode(before).Value == Decode(after).Value;

    public void Write(string id, OptimizerState value)
    {
        var state = Decode(value);
        if (state.Profile != _name) throw new InvalidOperationException("NVIDIA profile changed since backup.");
        uint settingId = SettingId(id);
        if (!state.OwnOverride)
            Check(Function<DeleteSetting>(0xe4a26362)(_session, _profile, settingId));
        else
        {
            ValidateValue(id, state.Value);
            var setting = NewSetting(settingId);
            BinaryPrimitives.WriteUInt32LittleEndian(setting.Current, state.Value);
            Check(Function<SetSetting>(0x577dd202)(_session, _profile, ref setting));
        }
        Check(Function<SessionCall>(0xfcbc7e14)(_session));
    }
    private static State Decode(OptimizerState state) => JsonSerializer.Deserialize<State>(state.Value) ?? throw new InvalidOperationException("Invalid NVIDIA backup.");
    private static void ValidateValue(string id, uint value)
    {
        if (id == "nvidia.power" && value > 5 || id == "nvidia.texture" && value is not (0 or 10 or 20 or 0xfffffff6))
            throw new InvalidOperationException("NVIDIA value is outside the supported backup/restore range; left unchanged.");
    }
    private static uint SettingId(string id) => id switch
    {
        "nvidia.power" => 0x1057EB71,
        "nvidia.texture" => 0x00CE2691,
        _ => throw new InvalidOperationException("NVIDIA setting is not allowlisted.")
    };
    private static string ValueName(string id, uint value) => id == "nvidia.power" ? value switch
    {
        0 => "Adaptive", 1 => "Prefer maximum performance", 2 => "Driver controlled",
        3 => "Consistent performance", 4 => "Minimum power", 5 => "Optimal power", _ => $"Value {value}"
    } : value switch { 0 => "Quality", 10 => "Performance", 20 => "High performance", 0xfffffff6 => "High quality", _ => $"Value {value}" };
    private T Function<T>(uint id) where T : Delegate
    {
        nint address = _query(id);
        if (address == 0) throw new NotSupportedException("This NVIDIA driver does not expose the required profile API.");
        return Marshal.GetDelegateForFunctionPointer<T>(address);
    }
    private static void Check(int status) { if (status != 0) throw new InvalidOperationException($"NVAPI status {status}. The setting may be unsupported or require administrator access."); }
    private static NvSetting NewSetting(uint id) => new()
    {
        Version = (uint)Marshal.SizeOf<NvSetting>() | 0x10000, Name = "", Id = id,
        Predefined = new byte[4100], Current = new byte[4100]
    };
    public void Dispose()
    {
        if (_library == 0) return;
        try
        {
            if (_session != 0 && _query(0xdad9cff8) is var destroy && destroy != 0)
                Marshal.GetDelegateForFunctionPointer<SessionCall>(destroy)(_session);
            if (_query is not null && _query(0xd22bdd7e) is var unload && unload != 0)
                Marshal.GetDelegateForFunctionPointer<Simple>(unload)();
        }
        finally { _session = 0; NativeLibrary.Free(_library); _library = 0; }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode, Pack = 4)]
    private struct NvSetting
    {
        public uint Version;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 2048)] public string Name;
        public uint Id, Type, Location, IsCurrentPredefined, IsPredefinedValid;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 4100)] public byte[] Predefined;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 4100)] public byte[] Current;
    }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode, Pack = 4)]
    private struct NvApplication
    {
        public uint Version, IsPredefined;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 2048)] public string AppName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 2048)] public string FriendlyName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 2048)] public string Launcher;
    }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode, Pack = 4)]
    private struct NvProfile
    {
        public uint Version;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 2048)] public string Name;
        public uint GpuSupport, IsPredefined, NumApps, NumSettings;
    }
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate nint QueryInterface(uint id);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int Simple();
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int CreateSession(out nint session);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int SessionCall(nint session);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl, CharSet = CharSet.Unicode)] private delegate int FindApplication(nint session, [MarshalAs(UnmanagedType.LPWStr)] string name, out nint profile, ref NvApplication app);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int GetProfile(nint session, nint profile, ref NvProfile info);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int GetSetting(nint session, nint profile, uint id, ref NvSetting setting);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int SetSetting(nint session, nint profile, ref NvSetting setting);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int DeleteSetting(nint session, nint profile, uint id);
}
