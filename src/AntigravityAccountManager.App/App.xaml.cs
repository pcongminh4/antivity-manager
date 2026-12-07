using System.Windows;
using AntigravityAccountManager.App.Composition;
using AntigravityAccountManager.App.Views;

namespace AntigravityAccountManager.App;

public partial class App : System.Windows.Application
{
    private TrayIconManager? _trayIconManager;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        var vm = AppBootstrapper.CreateMainViewModel();
        var window = new MainWindow { DataContext = vm };
        _trayIconManager = new TrayIconManager(window, vm);
        window.Show();
        await vm.InitializeAsync();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _trayIconManager?.Dispose();
        base.OnExit(e);
    }
}
