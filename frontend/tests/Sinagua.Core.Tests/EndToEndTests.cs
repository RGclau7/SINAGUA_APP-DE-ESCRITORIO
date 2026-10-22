using Microsoft.EntityFrameworkCore;
using Sinagua.Core.Api;
using Sinagua.Core.Auth;
using Sinagua.Core.Connectivity;
using Sinagua.Core.Data;
using Sinagua.Core.Padron;
using Sinagua.Core.Sync;
using Sinagua.Core.Users;

namespace Sinagua.Core.Tests;

/// <summary>
/// Contra la API real. Solo corre si se definen SINAGUA_E2E_URL (ej. http://localhost:8081/api/v1/),
/// SINAGUA_E2E_EMAIL y SINAGUA_E2E_PASSWORD (un administrador de una comunidad); si no, pasa sin hacer nada.
/// </summary>
public class EndToEndTests
{
    [Fact]
    public async Task Login_sync_and_offline_login_against_real_api()
    {
        var url = Environment.GetEnvironmentVariable("SINAGUA_E2E_URL");
        var email = Environment.GetEnvironmentVariable("SINAGUA_E2E_EMAIL");
        var password = Environment.GetEnvironmentVariable("SINAGUA_E2E_PASSWORD");
        if (url is null || email is null || password is null)
        {
            return;
        }

        using var testDb = new TestDb();
        var tokens = new InMemoryTokenStore();
        var api = new SinaguaApiClient(new HttpClient { BaseAddress = new Uri(url) }, tokens);
        var connectivity = new ConnectivityMonitor(api);
        var sync = new SyncService(testDb, api, []);
        using var auth = new AuthService(testDb, api, tokens, connectivity, sync);

        Assert.False((await auth.LoginAsync(email, "contraseña-equivocada")).Success);

        var login = await auth.LoginAsync(email, password);
        Assert.True(login.Success, login.Error);
        Assert.False(login.Session!.StartedOffline);

        await using (var db = testDb.CreateTestContext())
        {
            db.Record(new Nota { Texto = "e2e", Monto = 10m }, SyncOp.Create);
            await db.SaveChangesAsync();
        }

        // Ninguna entidad de negocio está registrada todavía en el servidor: se rechaza y queda en bitácora.
        var report = await sync.RunOnceAsync();
        Assert.Equal(SyncState.Idle, report.State);
        Assert.Equal(1, report.Rejected);
        await using (var check = testDb.CreateDbContext())
        {
            Assert.Equal("entity_not_supported", (await check.Outbox.SingleAsync()).RejectionCode);
            Assert.Equal(login.Session.CommunityId.ToString(), await check.GetSettingAsync(SettingKeys.CommunityId));
        }

        await auth.LogoutAsync();
        Assert.Null(tokens.Token);

        // Sin red (URL inalcanzable) entra con la credencial local.
        var offlineTokens = new InMemoryTokenStore();
        var offlineApi = new SinaguaApiClient(new HttpClient { BaseAddress = new Uri("http://127.0.0.1:9/api/v1/") }, offlineTokens);
        var offlineConnectivity = new ConnectivityMonitor(offlineApi);
        using var offlineAuth = new AuthService(testDb, offlineApi, offlineTokens, offlineConnectivity, new SyncService(testDb, offlineApi, []));
        var offline = await offlineAuth.LoginAsync(email, password);
        Assert.True(offline.Success, offline.Error);
        Assert.True(offline.Session!.StartedOffline);
    }

    [Fact]
    public async Task Admin_creates_user_on_desktop_and_new_user_logs_in()
    {
        var url = Environment.GetEnvironmentVariable("SINAGUA_E2E_URL");
        var email = Environment.GetEnvironmentVariable("SINAGUA_E2E_EMAIL");
        var password = Environment.GetEnvironmentVariable("SINAGUA_E2E_PASSWORD");
        if (url is null || email is null || password is null)
        {
            return;
        }

        using var testDb = new TestDb();
        var tokens = new InMemoryTokenStore();
        var api = new SinaguaApiClient(new HttpClient { BaseAddress = new Uri(url) }, tokens);
        var sync = new SyncService(testDb, api, [new UsersChangeApplier()]);
        using var auth = new AuthService(testDb, api, tokens, new ConnectivityMonitor(api), sync);
        var directory = new UserDirectory(testDb);

        var admin = (await auth.LoginAsync(email, password)).Session!;
        Assert.Equal(SyncState.Idle, (await sync.RunOnceAsync()).State);

        var newEmail = $"cobrador-{Guid.NewGuid():N}@sinagua.local";
        var created = await directory.CreateAsync(admin, new PersonForm("Cobrador", "E2E", null, "4150001111", "Calle de prueba 1, San Isidro"), newEmail, Panels.Cobrador, "clave-del-equipo-1");
        Assert.True(created.Success, created.Error);

        var report = await sync.RunOnceAsync();
        Assert.Equal(1, report.Pushed);

        var row = Assert.Single((await directory.ListAsync(admin, newEmail)).Rows);
        Assert.Equal(UserSyncState.Synced, row.State);
        Assert.NotNull(row.User.ServerUpdatedAt);

        // Edición con la versión del servidor como base, y desactivación.
        Assert.True((await directory.UpdateAsync(admin, created.User!.Id, new PersonForm("Cobrador", "E2E", "Editado", "4150001111", "Calle de prueba 1, San Isidro"), newEmail, Panels.Cobrador, null)).Success);
        Assert.Equal(1, (await sync.RunOnceAsync()).Pushed);

        // El nuevo usuario entra con la contraseña cuyo hash se generó en el equipo.
        var other = new SinaguaApiClient(new HttpClient { BaseAddress = new Uri(url) }, new InMemoryTokenStore());
        var login = await other.LoginAsync(new LoginRequest(newEmail, "clave-del-equipo-1", null));
        Assert.Equal(Panels.Cobrador, login.User.Panel);
        Assert.Equal("Cobrador E2E Editado", login.User.Name);

        Assert.True((await directory.SetActiveAsync(admin, created.User.Id, false)).Success);
        Assert.Equal(1, (await sync.RunOnceAsync()).Pushed);
        var ex = await Assert.ThrowsAsync<ApiException>(() => other.LoginAsync(new LoginRequest(newEmail, "clave-del-equipo-1", null)));
        Assert.Equal("account_inactive", ex.Code);
    }

    [Fact]
    public async Task Family_registered_offline_on_desktop_reaches_the_server_and_comes_back()
    {
        var url = Environment.GetEnvironmentVariable("SINAGUA_E2E_URL");
        var email = Environment.GetEnvironmentVariable("SINAGUA_E2E_EMAIL");
        var password = Environment.GetEnvironmentVariable("SINAGUA_E2E_PASSWORD");
        if (url is null || email is null || password is null)
        {
            return;
        }

        using var testDb = new TestDb();
        var tokens = new InMemoryTokenStore();
        var api = new SinaguaApiClient(new HttpClient { BaseAddress = new Uri(url) }, tokens);
        var sync = new SyncService(testDb, api, [new ViviendasChangeApplier(), new FamiliasChangeApplier(), new HabitantesChangeApplier()]);
        using var auth = new AuthService(testDb, api, tokens, new ConnectivityMonitor(api), sync);
        var padron = new PadronDirectory(testDb, new NoDebts());
        var admin = (await auth.LoginAsync(email, password)).Session!;

        // Alta completa en el equipo: vivienda, familia, titular y titular asignado (4 cambios).
        var street = $"Calle de prueba E2E {Guid.NewGuid():N}"[..32];
        var registered = await padron.RegisterFamilyAsync(admin, new FamilyRegistration(null, street, "Centro", null, null,
            new HabitanteForm("Prueba", "Equipo", "E2E", null)));
        Assert.True(registered.Success, registered.Error);
        var report = await sync.RunOnceAsync();
        Assert.Equal(0, report.Rejected);
        Assert.Equal(4, report.Pushed);

        var row = Assert.Single((await padron.ListFamiliasAsync(admin, street)).Rows);
        Assert.Equal(RowState.Synced, row.State);
        Assert.Equal("Prueba Equipo E2E", row.HeadName);
        Assert.NotNull(row.Familia.ServerUpdatedAt);

        // Baja de la vivienda: el servidor da de baja la familia y su titular, y los manda de regreso.
        Assert.True((await padron.DeactivateAsync(admin, LocalVivienda.Entity, row.Familia.ViviendaId, "Prueba automática")).Success);
        report = await sync.RunOnceAsync();
        Assert.Equal(1, report.Pushed);
        var inactive = Assert.Single((await padron.ListFamiliasAsync(admin, street, PadronStatus.Inactive)).Rows);
        Assert.Equal(PadronDirectory.CascadeVivienda, inactive.Familia.DeactivationReason);
        Assert.Equal(RowState.Synced, inactive.State);
    }

    [Fact]
    public async Task Expense_with_comprobante_and_a_delivery_reach_the_server()
    {
        var url = Environment.GetEnvironmentVariable("SINAGUA_E2E_URL");
        var email = Environment.GetEnvironmentVariable("SINAGUA_E2E_EMAIL");
        var password = Environment.GetEnvironmentVariable("SINAGUA_E2E_PASSWORD");
        if (url is null || email is null || password is null)
        {
            return;
        }

        using var testDb = new TestDb();
        var folder = Path.Combine(Path.GetTempPath(), "sinagua-e2e-" + Guid.NewGuid());
        var tokens = new InMemoryTokenStore();
        var api = new SinaguaApiClient(new HttpClient { BaseAddress = new Uri(url) }, tokens);
        var sync = new SyncService(testDb, api,
            [new ViviendasChangeApplier(), new FamiliasChangeApplier(), new HabitantesChangeApplier(), new UsersChangeApplier(),
             new Cuotas.CargosChangeApplier(), new Cobranza.PagosChangeApplier(), new Comunidad.AjustesChangeApplier(),
             new Ingresos.CategoriasIngresoChangeApplier(), new Ingresos.IngresosChangeApplier(), new Gastos.GastosChangeApplier(),
             new Entregas.EntregasChangeApplier()],
            afterSync: [new Gastos.ComprobanteUploader(testDb, api)]);
        using var auth = new AuthService(testDb, api, tokens, new ConnectivityMonitor(api), sync);
        var admin = (await auth.LoginAsync(email, password)).Session!;
        await sync.RunOnceAsync();
        var voider = new Movements.MovementVoider(testDb);

        // Gasto pequeño del fondo con más dinero, con su comprobante en PDF.
        var gastos = new Gastos.GastosDirectory(testDb, new Gastos.ComprobanteStore(folder));
        var fondo = (await gastos.FondosAsync(admin)).OrderByDescending(f => f.SaldoCents).First();
        Assert.True(fondo.SaldoCents >= 100, "La comunidad de prueba necesita algún fondo con dinero.");
        var ticket = Path.Combine(Path.GetTempPath(), $"ticket-e2e-{Guid.NewGuid()}.pdf");
        File.WriteAllText(ticket, "%PDF-1.4\n1 0 obj<<>>endobj\ntrailer<<>>\n%%EOF\n");
        var gasto = await gastos.RegisterAsync(admin, fondo.Id, "Prueba automática E2E", "1", gastos.Today, null, ticket);
        Assert.True(gasto.Success, gasto.Error);
        Assert.Equal(0, (await sync.RunOnceAsync()).Rejected);
        await sync.RunOnceAsync();
        var row = (await gastos.ListAsync(admin, search: "Prueba automática E2E")).Rows.Single(r => r.Gasto.Id == gasto.Id);
        Assert.True(row.Gasto.HasComprobante);
        Assert.False(row.Gasto.ComprobantePending);

        // Cobro de una cuota y la entrega de ese dinero.
        var cobranza = new Cobranza.CobranzaDirectory(testDb, new FolioService(testDb));
        var titular = (await cobranza.SearchAsync(admin, filtro: Cobranza.CobroFiltro.Deben)).Rows.First();
        var cell = (await cobranza.CellsAsync(admin, titular.Familia.Id)).First(c => c.Status == Cobranza.CellStatus.PorPagar && !c.IsAdvance);
        var pago = await cobranza.PayAsync(admin, titular.Familia.Id, [cell.Cargo.Id]);
        Assert.True(pago.Success, pago.Error);
        var entregas = new Entregas.EntregasDirectory(testDb);
        var corte = (await entregas.CortesAsync(admin)).Single(c => c.CobradorId == admin.UserId);
        var entrega = await entregas.RecibirAsync(admin, admin.UserId, (corte.TotalCents / 100m).ToString(System.Globalization.CultureInfo.InvariantCulture), null);
        Assert.True(entrega.Success, entrega.Error);
        Assert.Equal(0, (await sync.RunOnceAsync()).Rejected);

        // Se deja todo como estaba: se anulan la entrega, el cobro y el gasto.
        Assert.True((await voider.VoidAsync<Entregas.LocalEntrega>(admin, entrega.Id!.Value, "Prueba automática E2E")).Success);
        Assert.True((await voider.VoidAsync<Cobranza.LocalPago>(admin, pago.Recibo!.PagoId, "Prueba automática E2E")).Success);
        Assert.True((await voider.VoidAsync<Gastos.LocalGasto>(admin, gasto.Id!.Value, "Prueba automática E2E")).Success);
        Assert.Equal(0, (await sync.RunOnceAsync()).Rejected);
    }
}
