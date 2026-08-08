using System.Windows;
using AzureCostAlert.Services;

namespace AzureCostAlert;

public partial class App : System.Windows.Application
{
    private TrayApplication? _tray;

    private void OnStartup(object sender, StartupEventArgs e)
    {
        DispatcherUnhandledException += (_, args) =>
        {
            AppLogger.Error("Unhandled UI exception.", args.Exception);
            args.Handled = true;
        };
        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            AppLogger.Error("Unobserved background exception.", args.Exception);
            args.SetObserved();
        };
        var settings = new SettingsStore().Load();
        _tray = new TrayApplication(settings);
        _tray.Start();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _tray?.Dispose();
        base.OnExit(e);
    }
}
