namespace FortniteCinematicSettings.Services.Optimizer;

public sealed record OptimizerAction(string Id, string Name, string Description, bool DefaultSelected);
public sealed record OptimizerState(string Value, string Display);
public sealed record OptimizerStep(string Id, OptimizerState Before, OptimizerState After);
public sealed record OptimizerProgress(int Percent, string Message, bool Done = false, bool Success = false);
public sealed record OptimizerRequest(bool Undo, List<OptimizerStep> Steps);

public static class OptimizerCatalog
{
    public static IReadOnlyList<OptimizerAction> Actions { get; } =
    [
        new("power", "Windows power plan", "Switch Balanced or Power saver to the existing High Performance plan on AC power. Custom plans are preserved. Higher heat and power use.", true),
        new("service.maps", "Pause Downloaded Maps Manager", "Stop MapsBroker if running. Offline map downloads pause. Startup type stays unchanged; Windows can start it again.", true),
        new("service.sysmain", "Pause SysMain", "Optional: stop app preloading while optimizing. Can reduce background disk/CPU work but make app launches slower. Startup type stays unchanged.", false),
        new("nvidia.power", "NVIDIA: prefer maximum performance", "Fortnite profile only. Keeps GPU clocks higher under load; may increase heat and power use.", true),
        new("nvidia.texture", "NVIDIA: high-performance texture filtering", "Optional Profile Inspector setting: Texture filtering - Quality = High performance (20). May reduce filtering quality; driver and renderer support varies.", false)
    ];

    public static OptimizerAction Get(string id) => Actions.SingleOrDefault(x => x.Id == id)
        ?? throw new InvalidOperationException("This optimizer action is not allowed.");
}

public interface IOptimizerSystem
{
    OptimizerState Read(string id);
    OptimizerState Desired(string id, OptimizerState before);
    bool IsDesired(string id, OptimizerState before, OptimizerState desired);
    void Write(string id, OptimizerState value);
}
