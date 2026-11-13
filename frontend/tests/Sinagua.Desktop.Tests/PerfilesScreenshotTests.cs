using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Sinagua.Core.Api;
using Sinagua.Core.Audit;
using Sinagua.Core.Auth;
using Sinagua.Core.Connectivity;
using Sinagua.Core.Sync;
using Sinagua.Core.Tests;
using Sinagua.Core.Users;
using Sinagua.Desktop.ViewModels;
using Sinagua.Desktop.Views;

namespace Sinagua.Desktop.Tests;

/// <summary>
/// Capturas de perfiles y seguridad (superadministrador, activación, cobrador). Solo guarda
/// imágenes si se define SINAGUA_SNAPSHOTS.
/// </summary>
public class PerfilesScreenshotTests
{
    internal sealed record App(MainViewModel Vm, MainWindow Window, FakeApi Api, ThemeViewModel Theme, ConnectionStatusViewModel Connection, TestDb Db) : IDisposable
    {
        public void Dispose() => Db.Dispose();
    }

    internal static App Start(int width = 1366, int height = 768)
    {
        var db = new TestDb();
        var api = new FakeApi();
        var connectivity = new ConnectivityMonitor(api);
        var sync = new SyncService(db, api, [new UsersChangeApplier()]);
        var connection = new ConnectionStatusViewModel(connectivity, sync, new SyncScheduler(sync, connectivity));
        var auth = new AuthService(db, api, new InMemoryTokenStore(), connectivity, sync);
        var directory = new UserDirectory(db);
        var theme = new ThemeViewModel(PreferencesStore.InMemory());
        var vm = new MainViewModel(connection, auth, directory, sync, theme, PreferencesStore.InMemory(), api, new AuditQuery(db), new Sinagua.Core.Padron.PadronDirectory(db, new Sinagua.Core.Padron.NoDebts()), new Sinagua.Core.Cuotas.CuotasDirectory(db), new Sinagua.Core.Movements.MovementVoider(db), new Sinagua.Core.Cobranza.CobranzaDirectory(db, new Sinagua.Core.Data.FolioService(db)), new Sinagua.Core.Comunidad.AjustesDirectory(db), new Sinagua.Core.Ingresos.IngresosDirectory(db), GastosTests.Directory(db), new Sinagua.Core.Entregas.EntregasDirectory(db), new Sinagua.Core.Alertas.AlertasDirectory(db), new Sinagua.Core.Reportes.ReportesDirectory(db));
        var window = new MainWindow(auth) { DataContext = vm, Width = width, Height = height };
        window.Show();
        return new App(vm, window, api, theme, connection, db);
    }

    internal static async Task<ShellViewModel> LoginAsync(App app, string email, string panel)
    {
        app.Api.AddUser(email, "clave-correcta", panel: panel);
        var login = (LoginViewModel)app.Vm.CurrentPage;
        login.Email = email;
        login.Password = "clave-correcta";
        await login.LoginCommand.ExecuteAsync(null);
        Dispatcher.UIThread.RunJobs();
        return Assert.IsType<ShellViewModel>(app.Vm.CurrentPage);
    }

    [AvaloniaTheory]
    [InlineData(ThemeMode.Light, "claro")]
    [InlineData(ThemeMode.Dark, "oscuro")]
    public async Task Superadmin_communities_table(ThemeMode mode, string suffix)
    {
        using var app = Start();
        app.Theme.SetModeCommand.Execute(mode);
        var salto = Guid.NewGuid();
        app.Api.Communities.Add(new CommunitySummary(Guid.NewGuid(), "San Isidro", "Guanajuato", "San Miguel de Allende", "Camino al pozo s/n", "4151234567", null, true,
            "Barrio de Arriba", 14, new CommunityAdmin(Guid.NewGuid(), "Guadalupe Martínez Ruiz", "4151112233", "lupita@sanisidro.mx")));
        app.Api.Communities.Add(new CommunitySummary(salto, "El Salto", "Guanajuato", "Dolores Hidalgo", "Calle del pozo s/n", "4181234567", null, true,
            "El Salto", 6, new CommunityAdmin(Guid.NewGuid(), "Felipe Ramírez Soto", "4182223344", "felipe@elsalto.mx")));
        app.Api.Communities.Add(new CommunitySummary(Guid.NewGuid(), "La Cañada", "Guanajuato", "San Miguel de Allende", "La Cañada de la Virgen, km 3", "4157654321", null, false,
            "La Cañada", 3, new CommunityAdmin(Guid.NewGuid(), "José Núñez Peña", "4157778899", "jose@lacanada.mx")));
        app.Api.Communities.Add(new CommunitySummary(Guid.NewGuid(), "Los Rodríguez", "Guanajuato", "San Felipe", "Rancho Los Rodríguez", "4285551122", null, true,
            null, 0, null));
        app.Api.CommunityUsers[salto] = [
            new CommunityUser(Guid.NewGuid(), "Felipe Ramírez Soto", "4182223344", "felipe@elsalto.mx", "administrador", true),
            new CommunityUser(Guid.NewGuid(), "María López Díaz", "4183334455", "maria@elsalto.mx", "cobrador", true),
            new CommunityUser(Guid.NewGuid(), "Pedro Gómez Luna", "4184445566", "pedro@elsalto.mx", "cobrador", true),
        ];

        var shell = await LoginAsync(app, "superadmin@sinagua.test", "superadministrador");
        var communities = Assert.IsType<CommunitiesViewModel>(shell.CurrentContent);
        await communities.RefreshAsync();
        Save(app.Window, $"perfiles-comunidades-{suffix}");

        communities.Search = "lopez";
        communities.Search = "san miguel";
        Save(app.Window, $"perfiles-comunidades-buscar-{suffix}");
        communities.Search = "";
        communities.IsFilterInactive = true;
        Save(app.Window, $"perfiles-comunidades-inactivas-{suffix}");
        communities.IsFilterAll = true;

        if (mode == ThemeMode.Dark)
        {
            app.Theme.SetModeCommand.Execute(ThemeMode.Light);
            return;
        }

        // Menú de 3 puntos de la segunda fila.
        Dispatcher.UIThread.RunJobs();
        var dots = app.Window.GetVisualDescendants().OfType<Button>().Where(b => b.Flyout is MenuFlyout).Skip(1).First();
        dots.Flyout!.ShowAt(dots);
        await Task.Delay(100);
        var popup = TopLevel.GetTopLevel(app.Window.GetVisualDescendants().OfType<MenuItem>().FirstOrDefault()) as TopLevel;
        Save(app.Window, "perfiles-comunidades-menu-claro", popup);
        dots.Flyout.Hide();

        // Cambiar administrador: primero crea su PIN.
        var row = communities.Communities.Single(r => r.Name == "El Salto");
        await communities.Dialog.OpenChangeAdminAsync(row);
        communities.Dialog.Password = "clave-correcta";
        communities.Dialog.NewPin = "482913";
        communities.Dialog.NewPinConfirmation = "482913";
        Save(app.Window, "perfiles-crear-pin-claro");
        await communities.Dialog.SavePinCommand.ExecuteAsync(null);
        communities.Dialog.Candidate = communities.Dialog.Candidates.First();
        communities.Dialog.AdminPin = "000000";
        await communities.Dialog.SaveAdminCommand.ExecuteAsync(null);
        Save(app.Window, "perfiles-cambiar-admin-pin-incorrecto-claro");
        communities.Dialog.AdminPin = "482913";
        await communities.Dialog.SaveAdminCommand.ExecuteAsync(null);
        Save(app.Window, "perfiles-cambiar-admin-listo-claro");

        // Cambiar administrador a alguien que todavía no está en la app.
        await communities.Dialog.OpenChangeAdminAsync(communities.Communities.Single(r => r.Name == "El Salto"));
        communities.Dialog.AdminIsNew = true;
        communities.Dialog.NewAdminName = "Rosa Martínez";
        communities.Dialog.NewAdminEmail = "rosa@salto.mx";
        communities.Dialog.NewAdminPhone = "4151234567";
        Save(app.Window, "perfiles-cambiar-admin-persona-nueva-claro");
        communities.Dialog.CloseCommand.Execute(null);

        await communities.Dialog.OpenToggleActiveAsync(communities.Communities.Single(r => r.Name == "El Salto"));
        communities.Dialog.ToggleMotivo = "El comité pidió pausar el sistema";
        communities.Dialog.ToggleConfirmName = "El Salto";
        Save(app.Window, "perfiles-desactivar-claro");
        communities.Dialog.CloseCommand.Execute(null);
    }

    [AvaloniaFact]
    public async Task Activation_and_two_factor_screens()
    {
        using var app = Start();
        app.Theme.SetModeCommand.Execute(ThemeMode.Light);
        app.Api.AddUser("lupita@sanisidro.mx", "clave-correcta");
        app.Api.TwoFactorCode = "482913";

        var login = (LoginViewModel)app.Vm.CurrentPage;
        login.Email = "lupita@sanisidro.mx";
        login.Password = "clave-correcta";
        await login.LoginCommand.ExecuteAsync(null);
        login.Code = "4829";
        Save(app.Window, "perfiles-codigo-equipo-nuevo-claro");
        login.CancelCodeCommand.Execute(null);

        login.ShowActivationCommand.Execute(null);
        login.ActivationEmail = "rosa@sanisidro.mx";
        login.ActivationPin = "246810";
        login.ActivationPassword = login.ActivationPasswordConfirmation = "mi-clave-segura";
        Save(app.Window, "perfiles-activar-cuenta-claro");
        await login.ActivateCommand.ExecuteAsync(null); // sin foto: aviso emergente
        Save(app.Window, "perfiles-activar-falta-foto-claro");
        FormAlertViewModel.Current.CloseCommand.Execute(null);

        var photo = Path.Combine(Path.GetTempPath(), "mi-foto.jpg");
        File.WriteAllBytes(photo, new byte[100]);
        login.SetPhoto(photo);
        await login.ActivateCommand.ExecuteAsync(null); // el PIN de prueba no existe: vencido
        Save(app.Window, "perfiles-activar-pin-vencido-claro");
    }

    [AvaloniaFact]
    public async Task Invite_by_email()
    {
        using var app = Start();
        app.Theme.SetModeCommand.Execute(ThemeMode.Light);
        app.Api.Communities.Add(new CommunitySummary(Guid.NewGuid(), "Los Rodríguez", "Guanajuato", "San Felipe", "Rancho Los Rodríguez", "4285551122", null, true,
            null, 1, new CommunityAdmin(Guid.NewGuid(), "Martha Rodríguez Gil", "4285550000", "martha@rodriguez.mx", Status: "pending")));
        var shell = await LoginAsync(app, "superadmin@sinagua.test", "superadministrador");
        var communities = Assert.IsType<CommunitiesViewModel>(shell.CurrentContent);
        await communities.RefreshAsync();
        Save(app.Window, "perfiles-admin-pendiente-claro");

        communities.Dialog.OpenInvite(communities.Communities.First());
        communities.Dialog.InviteName = "Rosa Méndez Luna";
        communities.Dialog.InviteEmail = "rosa@rodriguez.mx";
        communities.Dialog.InviteAsCobrador = true;
        Save(app.Window, "perfiles-alta-por-correo-claro");
        await communities.Dialog.SendInviteCommand.ExecuteAsync(null);
        Save(app.Window, "perfiles-alta-por-correo-enviado-claro");

        communities.NewCommand.Execute(null);
        communities.Name = "El Mezquite";
        communities.Municipality = "Dolores Hidalgo";
        communities.Zone = "Barrio de Abajo";
        await Task.Delay(300);
        Save(app.Window, "perfiles-registrar-comunidad-claro");
    }

    [AvaloniaFact]
    public async Task Cobrador_expense_over_the_limit_and_admin_authorizations()
    {
        using var app = Start();
        app.Theme.SetModeCommand.Execute(ThemeMode.Light);
        var admin = new UserSession(Guid.NewGuid(), "Guadalupe Martínez", "lupita@sanisidro.mx", Panels.Admin, [Panels.Admin], app.Api.CommunityId, "San Isidro", false);
        await IngresosTests.SeedAsync(app.Db, admin);
        await using (var ctx = app.Db.CreateDbContext())
        {
            ctx.Add(new Sinagua.Core.Comunidad.LocalAjustes { Id = app.Api.CommunityId, CommunityName = "San Isidro", TopeEgresoCents = 50000, DiasPago = [1, 2, 3, 4, 5],
                Paquetes = [new Sinagua.Core.Comunidad.Paquete("p1", "Paquete 1", 1, 15000)] });
            await ctx.SaveChangesAsync();
        }

        // Cobrador: salida de más del tope.
        var shell = await LoginAsync(app, "juan@sanisidro.mx", "cobrador");
        shell.SelectedModule = shell.Modules.First(m => m.Title == ModuleViewModel.DineroKey);
        var dinero = Assert.IsType<DineroViewModel>(shell.CurrentContent);
        dinero.IsSalidas = true;
        await dinero.Salidas.RefreshAsync();
        dinero.Salidas.NewGastoCommand.Execute(null);
        dinero.Salidas.FormFondo = dinero.Salidas.FondoOptions.First(f => f.Name == "Renta del salón");
        dinero.Salidas.FormConcepto = "Refacción de la bomba";
        dinero.Salidas.FormAmount = "750";
        dinero.Salidas.FormCodigo = "482913";
        await Task.Delay(300);
        Save(app.Window, "perfiles-cobrador-salida-sobre-tope-claro");
        await shell.LogoutCommand.ExecuteAsync(null);
        Dispatcher.UIThread.RunJobs();

        // Administrador: Autorizaciones y el tope en Cómo se cobra.
        var adminShell = await LoginAsync(app, "admin@sanisidro.mx", "administrador");
        adminShell.SelectedModule = adminShell.Modules.First(m => m.Title == ModuleViewModel.AutorizacionesKey);
        var autorizaciones = Assert.IsType<AutorizacionesViewModel>(adminShell.CurrentContent);
        app.Api.Autorizaciones.Add(new AutorizacionInfo(Guid.NewGuid(), Guid.NewGuid(), "Juan Pérez Gómez", 120000, "Refacción de la bomba", "usada",
            DateTimeOffset.Now.AddHours(-2), DateTimeOffset.Now.AddHours(-3), "Guadalupe Martínez", DateTimeOffset.Now.AddHours(-2.5), 98000, Guid.NewGuid()));
        app.Api.Autorizaciones.Add(new AutorizacionInfo(Guid.NewGuid(), Guid.NewGuid(), "Juan Pérez Gómez", 60000, "Cloro", "vencida",
            DateTimeOffset.Now.AddDays(-1), DateTimeOffset.Now.AddDays(-1).AddMinutes(-30), "Guadalupe Martínez", null, null, null));
        await autorizaciones.RefreshAsync();
        Save(app.Window, "perfiles-autorizaciones-claro");
        autorizaciones.NewCommand.Execute(null);
        autorizaciones.FormMonto = "1200";
        autorizaciones.FormMotivo = "Refacción de la bomba";
        await autorizaciones.GenerateCommand.ExecuteAsync(null);
        await Task.Delay(300);
        Save(app.Window, "perfiles-autorizacion-codigo-claro");
        autorizaciones.CloseFormCommand.Execute(null);

        adminShell.SelectedModule = adminShell.Modules.First(m => m.Title == ModuleViewModel.CuotasKey);
        var cuotas = Assert.IsType<CuotasViewModel>(adminShell.CurrentContent);
        cuotas.IsAjustes = true;
        await cuotas.Ajustes.RefreshAsync();
        Dispatcher.UIThread.RunJobs();
        var scroll = app.Window.GetVisualDescendants().OfType<TextBox>().FirstOrDefault(t => t.Name == "FormTope");
        scroll?.BringIntoView();
        Save(app.Window, "perfiles-ajustes-tope-claro");
    }

    internal static void Save(Window window, string name, TopLevel? popup = null)
    {
        var dir = Environment.GetEnvironmentVariable("SINAGUA_SNAPSHOTS");
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        if (dir is null)
        {
            return;
        }

        Directory.CreateDirectory(dir);
        window.CaptureRenderedFrame()?.Save(Path.Combine(dir, name + ".png"));
        if (popup is not null && popup != window)
        {
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            popup.CaptureRenderedFrame()?.Save(Path.Combine(dir, name + "-ventana.png"));
        }
    }
}
