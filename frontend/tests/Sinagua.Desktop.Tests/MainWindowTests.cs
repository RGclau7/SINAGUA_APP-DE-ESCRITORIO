using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using Sinagua.Core.Api;
using Sinagua.Core.Audit;
using Sinagua.Core.Auth;
using Sinagua.Core.Connectivity;
using Sinagua.Core.Sync;
using Sinagua.Core.Users;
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
        api.AddUser("tesorero@sinagua.mx", "clave-correcta");
        api.AddUser("cobra@sinagua.mx", "clave-correcta", panel: "cobrador");
        var connectivity = new ConnectivityMonitor(api);
        var sync = new SyncService(db, api, []);
        var connection = new ConnectionStatusViewModel(connectivity, sync, new SyncScheduler(sync, connectivity));
        var auth = new AuthService(db, api, new InMemoryTokenStore(), connectivity, sync);
        var vm = new MainViewModel(connection, auth, new UserDirectory(db), sync, new ThemeViewModel(PreferencesStore.InMemory()), PreferencesStore.InMemory(), api, new AuditQuery(db), new Sinagua.Core.Padron.PadronDirectory(db, new Sinagua.Core.Padron.NoDebts()), new Sinagua.Core.Cuotas.CuotasDirectory(db), new Sinagua.Core.Movements.MovementVoider(db), new Sinagua.Core.Cobradores.AsignacionesDirectory(db), new Sinagua.Core.Cobranza.CobranzaDirectory(db, new Sinagua.Core.Data.FolioService(db)));
        var window = new MainWindow(auth) { DataContext = vm };
        window.Show();
        return (window, vm, api, db);
    }

    private static async Task<ShellViewModel> LoginAsync(MainWindow window, MainViewModel vm, string email)
    {
        var login = (LoginViewModel)vm.CurrentPage;
        login.Email = email;
        login.Password = "clave-correcta";
        await login.LoginCommand.ExecuteAsync(null);
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        return Assert.IsType<ShellViewModel>(vm.CurrentPage);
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
    public async Task Wrong_password_shows_error()
    {
        var (window, vm, _, db) = Create();
        using var _db = db;

        var login = (LoginViewModel)vm.CurrentPage;
        login.Email = "tesorero@sinagua.mx";
        login.Password = "mala";
        await login.LoginCommand.ExecuteAsync(null);
        window.UpdateLayout();

        Assert.IsType<LoginViewModel>(vm.CurrentPage);
        Assert.Equal("Correo o contraseña incorrectos.", login.ErrorMessage);
        Snapshot(window, "login-error");
    }

    [AvaloniaFact]
    public async Task Admin_login_shows_full_menu_and_goes_online()
    {
        var (window, vm, api, db) = Create();
        using var _db = db;

        var shell = await LoginAsync(window, vm, "tesorero@sinagua.mx");
        Assert.Equal("Inicio", shell.SelectedModule.Title);
        Assert.Contains(shell.Modules, m => m.Title == "Usuarios y permisos");
        Assert.DoesNotContain(shell.Modules, m => m.Title == "Comunidades");
        Assert.Equal("Administrador · San Isidro", shell.Subtitle);

        await shell.Connection.SyncNowCommand.ExecuteAsync(null);
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();

        Assert.True(shell.Connection.IsOnline);
        Assert.Single(api.Registrations);
        Assert.StartsWith("Todo al día", shell.Connection.SyncMessage);
        Snapshot(window, "panel-administrador");
    }

    [AvaloniaFact]
    public async Task Cobrador_sees_only_his_modules()
    {
        var (window, vm, _, db) = Create();
        using var _db = db;

        var shell = await LoginAsync(window, vm, "cobra@sinagua.mx");

        Assert.Equal(["Inicio", "Mis viviendas", "Cobranza", "Entregas y cortes"], shell.Modules.Select(m => m.Title));
        Snapshot(window, "panel-cobrador");
    }

    [AvaloniaFact]
    public async Task Logout_returns_to_login()
    {
        var (window, vm, _, db) = Create();
        using var _db = db;
        var shell = await LoginAsync(window, vm, "tesorero@sinagua.mx");

        await shell.LogoutCommand.ExecuteAsync(null);
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();

        Assert.IsType<LoginViewModel>(vm.CurrentPage);
    }

    [AvaloniaFact]
    public async Task Admin_manages_users_offline()
    {
        var (window, vm, api, db) = Create();
        using var _db = db;
        var shell = await LoginAsync(window, vm, "tesorero@sinagua.mx");

        api.Offline = true;
        await shell.Connection.SyncNowCommand.ExecuteAsync(null);
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        Assert.False(shell.Connection.IsOnline);
        shell.SelectedModule = shell.Modules.First(m => m.Title == ModuleViewModel.UsersKey);
        var users = Assert.IsType<UsersViewModel>(shell.CurrentContent);
        window.UpdateLayout();

        Assert.False(users.IsFormOpen);
        users.NewCommand.Execute(null); // botón "+"
        Assert.True(users.IsFormOpen);
        users.FormGivenNames = "Lupita";
        users.FormPaternalSurname = "Hernández";
        users.FormPhone = "415 123 4567";
        users.FormAddress = "Calle del Pozo 3, San Isidro";
        users.FormEmail = "lupita@sinagua.mx";
        users.FormRole = users.Roles.First(r => r.Value == "cobrador");
        users.FormPassword = "clave-segura-123";
        await users.SaveCommand.ExecuteAsync(null);
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();

        var row = Assert.Single(users.Rows);
        Assert.Equal("Activo · pendiente", row.StatusLabel);
        Assert.Equal(1, shell.Connection.PendingCount);
        Assert.Contains("cuando haya internet", users.Notice);
        Assert.False(users.IsFormOpen); // al guardar vuelve a la tabla
        Snapshot(window, "usuarios-sin-conexion");

        // Clic en la fila: se abre el panel para editarla.
        users.Selected = row;
        Assert.True(users.IsFormOpen);
        Assert.Equal("Editar usuario", users.FormTitle);
        users.CloseFormCommand.Execute(null);
        Assert.False(users.IsFormOpen);

        users.NewCommand.Execute(null);
        users.FormGivenNames = "Otra";
        users.FormPaternalSurname = "Persona";
        users.FormPhone = "4159876543";
        users.FormAddress = "Calle 2, San Isidro";
        users.FormEmail = "lupita@sinagua.mx";
        users.FormPassword = "clave-segura-123";
        await users.SaveCommand.ExecuteAsync(null);
        Assert.True(users.MessageIsError);
        Assert.Equal("Ese correo ya está registrado.", users.Message);
        Assert.True(users.IsFormOpen); // con error, el panel sigue abierto
    }

    [AvaloniaFact]
    public async Task Cobrador_has_no_users_module()
    {
        var (window, vm, _, db) = Create();
        using var _db = db;

        var shell = await LoginAsync(window, vm, "cobra@sinagua.mx");

        Assert.DoesNotContain(shell.Modules, m => m.Title == ModuleViewModel.UsersKey);
    }
}
