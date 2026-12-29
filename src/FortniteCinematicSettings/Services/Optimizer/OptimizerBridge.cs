using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Security.Principal;
using System.Text.Json;

namespace FortniteCinematicSettings.Services.Optimizer;

public static class OptimizerBridge
{
    public static bool IsAdministrator => new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator);

    public static async Task<bool> RunAsync(OptimizerRequest request, IProgress<OptimizerProgress> progress)
    {
        if (new IniSettingsService().IsFortniteRunning())
            throw new InvalidOperationException("Close Fortnite before applying or undoing optimization.");
        if (IsAdministrator)
            return await Task.Run(() => new OptimizerEngine(new WindowsOptimizerSystem(), new OptimizerStore()).Execute(request, progress.Report));

        string pipeName = "fgmu-optimizer-" + Guid.NewGuid().ToString("N");
        using var pipe = new NamedPipeServerStream(pipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        var start = new ProcessStartInfo(Environment.ProcessPath!)
        {
            UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden,
            Arguments = "--optimizer-worker " + pipeName
        };
        progress.Report(new(0, "Waiting for Windows administrator approval for this app."));
        using var process = Process.Start(start) ?? throw new IOException("Could not start optimizer worker.");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        try { await pipe.WaitForConnectionAsync(timeout.Token); }
        catch (OperationCanceledException)
        { throw new IOException("Administrator connection timed out. Approve with this Windows account. No request was sent to the worker."); }
        using var reader = new StreamReader(pipe, leaveOpen: true);
        using var writer = new StreamWriter(pipe, leaveOpen: true) { AutoFlush = true };
        await writer.WriteLineAsync(JsonSerializer.Serialize(request));
        bool result = false, finished = false;
        using var operationTimeout = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        while (await reader.ReadLineAsync(operationTimeout.Token) is { } line)
        {
            if (line.Length > 128 * 1024) throw new IOException("Invalid optimizer response.");
            var message = JsonSerializer.Deserialize<OptimizerProgress>(line) ?? throw new IOException("Invalid optimizer response.");
            progress.Report(message);
            if (message.Done) { finished = true; result = message.Success; break; }
        }
        if (!finished) throw new IOException("Optimizer worker disconnected. Use Undo to recover any saved changes.");
        await process.WaitForExitAsync(operationTimeout.Token);
        return result;
    }

    public static async Task<int> RunWorkerAsync(string pipeName)
    {
        if (!pipeName.StartsWith("fgmu-optimizer-", StringComparison.Ordinal) ||
            !Guid.TryParseExact(pipeName["fgmu-optimizer-".Length..], "N", out _) || !IsAdministrator) return 1;
        using var pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        try
        {
            await pipe.ConnectAsync(15000);
            using var reader = new StreamReader(pipe, leaveOpen: true);
            using var writer = new StreamWriter(pipe, leaveOpen: true) { AutoFlush = true };
            void Report(OptimizerProgress message) => writer.WriteLine(JsonSerializer.Serialize(message));
            try
            {
                using var inputTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
                string line = await reader.ReadLineAsync(inputTimeout.Token) ?? throw new IOException("No optimizer request.");
                if (line.Length > 128 * 1024) throw new IOException("Optimizer request too large.");
                var request = JsonSerializer.Deserialize<OptimizerRequest>(line) ?? throw new IOException("Invalid optimizer request.");
                if (new IniSettingsService().IsFortniteRunning()) throw new InvalidOperationException("Close Fortnite before applying or undoing optimization.");
                return await Task.Run(() => new OptimizerEngine(new WindowsOptimizerSystem(), new OptimizerStore()).Execute(request, Report)) ? 0 : 1;
            }
            catch (Exception ex) { Report(new(100, ex.Message, true, false)); return 1; }
        }
        catch { return 1; }
    }
}
