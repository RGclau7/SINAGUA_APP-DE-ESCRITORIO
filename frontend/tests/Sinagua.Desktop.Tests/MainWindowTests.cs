using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using Sinagua.Core.Connectivity;
using Sinagua.Core.Sync;
using Sinagua.Core.Tests;
using Sinagua.Desktop.ViewModels;
using Sinagua.Desktop.Views;

namespace Sinagua.Desktop.Tests;

public class MainWindowTests
{
    private static (MainWindow Window, MainViewModel Vm, FakeApi Api, TestDb Db) Create()
    {
        var db = new TestDb();
        var api = new FakeApi();
        var connectivity = new ConnectivityMonitor(api);
        var sync = new SyncService(db, api, []);
        var connection = new ConnectionStatusViewModel(connectivity, sync, new SyncScheduler(sync, connectivity));
        var vm = new MainViewModel(connection);
        var window = new MainWindow { DataContext = vm };
        window.Show();
        return (window, vm, api, db);
    }

    private static void Snapshot(Window window, string name)
    {
        var dir = Environment.GetEnvironmentVariable("SINAGUA_SNAPSHOTS");
        if (dir is null)
        {
            return;
        }

        Directory.CreateDirectory(dir);
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        window.CaptureRenderedFrame()?.Save(Path.Combine(dir, name + ".png"));
    }

    [AvaloniaFact]
    public void Starts_on_login_screen()
    {
        var (window, vm, _, db) = Create();
        using var _db = db;

        Assert.IsType<LoginViewModel>(vm.CurrentPage);
        Assert.NotNull(window.GetVisualDescendants().OfType<LoginView>().FirstOrDefault());
        Snapshot(window, "login");
    }

    [AvaloniaFact]
    public async Task Login_shows_module_menu_and_connection_indicator()
    {
        var (window, vm, api, db) = Create();
        using var _db = db;

        var login = (LoginViewModel)vm.CurrentPage;
        login.Email = "tesorero@sinagua.mx";
        login.LoginCommand.Execute(null);
        window.UpdateLayout();

        var shell = Assert.IsType<ShellViewModel>(vm.CurrentPage);
        Assert.Equal("Inicio", shell.SelectedModule.Title);
        Assert.Contains(shell.Modules, m => m.Title == "Cobranza");
        Assert.False(shell.Connection.IsOnline);
        Assert.Equal("Sin conexión", shell.Connection.StatusText);
        Snapshot(window, "menu-sin-conexion");

        await shell.Connection.SyncNowCommand.ExecuteAsync(null);
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();

        Assert.True(shell.Connection.IsOnline);
        Assert.Equal("En línea", shell.Connection.StatusText);
        Assert.Single(api.Registrations);
        Assert.StartsWith("Sincronizado", shell.Connection.SyncMessage);

        shell.SelectedModule = shell.Modules.First(m => m.Title == "Cobranza");
        window.UpdateLayout();
        Snapshot(window, "menu-en-linea");
    }
}
