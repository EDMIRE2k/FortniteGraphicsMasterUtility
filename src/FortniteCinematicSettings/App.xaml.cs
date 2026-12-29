using System.Configuration;
using System.Data;
using System.Windows;

namespace FortniteCinematicSettings;

/// <summary>
/// Interaction logic for App.xaml
/// </summary>
public partial class App : Application
{
    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (e.Args.Length == 2 && e.Args[0] == "--optimizer-worker")
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            int code = await Services.Optimizer.OptimizerBridge.RunWorkerAsync(e.Args[1]);
            Shutdown(code);
            return;
        }
        if (MainWindow is null) new MainWindow().Show();
    }
}

