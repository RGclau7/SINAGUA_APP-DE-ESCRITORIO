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

        communities.Dialog.OpenToggleActive(communities.Communities.Single(r => r.Name == "El Salto"));
        Save(app.Window, "perfiles-desactivar-claro");
        communities.Dialog.CloseCommand.Execute(null);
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
