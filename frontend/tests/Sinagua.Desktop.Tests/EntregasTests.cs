using Avalonia.Headless.XUnit;
using Sinagua.Core.Auth;
using Sinagua.Core.Cobranza;
using Sinagua.Core.Connectivity;
using Sinagua.Core.Data;
using Sinagua.Core.Entregas;
using Sinagua.Core.Movements;
using Sinagua.Core.Sync;
using Sinagua.Core.Tests;
using Sinagua.Desktop.ViewModels;

namespace Sinagua.Desktop.Tests;

public class EntregasTests
{
    private static readonly UserSession Admin = new(Guid.NewGuid(), "Ana López", "a@x.mx", Panels.Admin, [Panels.Admin], Guid.NewGuid(), "San Isidro", false);

    internal static readonly UserSession Jose = new(Guid.NewGuid(), "José Martínez", "j@x.mx", Panels.Cobrador, [Panels.Cobrador], Admin.CommunityId, "San Isidro", false);

    internal static EntregasViewModel Create(TestDb db, UserSession session)
    {
        var api = new FakeApi { Offline = true };
        var connectivity = new ConnectivityMonitor(api);
        var sync = new SyncService(db, api, []);
        var connection = new ConnectionStatusViewModel(connectivity, sync, new SyncScheduler(sync, connectivity));
        return new EntregasViewModel(new EntregasDirectory(db), new MovementVoider(db), session, connection, sync);
    }

    /// <summary>José cobra a dos titulares (lo vencido de cada uno) y Ana a uno.</summary>
    public static async Task SeedAsync(TestDb db, UserSession admin, UserSession cobrador)
    {
        await CobranzaTests.SeedAsync(db, admin);
        var cobranza = new CobranzaDirectory(db, new FolioService(db));
        async Task PayAsync(UserSession who, string search)
        {
            var row = (await cobranza.SearchAsync(who, search)).Rows[0];
            var cells = (await cobranza.CellsAsync(who, row.Familia.Id)).Where(c => c.Status == CellStatus.PorPagar && !c.IsAdvance).Take(1);
            Assert.True((await cobranza.PayAsync(who, row.Familia.Id, [.. cells.Select(c => c.Cargo.Id)])).Success);
        }
        await PayAsync(cobrador, "juana");
        await PayAsync(cobrador, "torres");
        await PayAsync(admin, "teresa");
    }

    [AvaloniaFact]
    public async Task Admin_receives_a_corte_and_a_difference_needs_a_note()
    {
        using var db = new TestDb();
        await SeedAsync(db, Admin, Jose);
        var vm = Create(db, Admin);
        await vm.RefreshAsync();

        Assert.Equal(["José Martínez", "Ana López"], vm.Cortes.Select(c => c.Nombre));
        Assert.Equal("Por recibir: $450.00", vm.Resumen);

        vm.SelectedCorte = vm.Cortes[0];
        await Task.Delay(100);
        Assert.Equal(2, vm.Recibos.Count);
        Assert.Equal("300", vm.Counted);
        Assert.Equal("Completa: coincide con el corte.", vm.DiferenciaLabel);

        vm.Counted = "250";
        Assert.Equal("Faltan $50.00: explique en la nota.", vm.DiferenciaLabel);
        await vm.RecibirCommand.ExecuteAsync(null);
        Assert.Equal("Faltan $50.00: explique la diferencia en la nota.", vm.Message);

        vm.Note = "Faltó un billete; lo trae mañana";
        await vm.RecibirCommand.ExecuteAsync(null);
        Assert.Equal(["Ana López"], vm.Cortes.Select(c => c.Nombre));

        vm.IsHechas = true;
        await vm.RefreshAsync();
        var entrega = Assert.Single(vm.Entregas);
        Assert.Equal("Faltaron $50.00", entrega.Diferencia);

        // Anularla devuelve los recibos al corte de José.
        vm.SelectedEntrega = entrega;
        vm.VoidReason = "Se contó mal el dinero";
        await vm.VoidCommand.ExecuteAsync(null);
        Assert.Equal(2, vm.Cortes.Count);
    }

    [AvaloniaFact]
    public async Task Cobrador_sees_only_his_own_corte()
    {
        using var db = new TestDb();
        await SeedAsync(db, Admin, Jose);
        var vm = Create(db, Jose);
        await vm.RefreshAsync();

        var corte = Assert.Single(vm.Cortes);
        Assert.Equal("José Martínez", corte.Nombre);
        Assert.Equal("Tiene por entregar: $300.00", vm.Resumen);
        Assert.False(vm.IsAdmin);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => new EntregasDirectory(db).CorteAsync(Jose, Admin.UserId));
    }

    [AvaloniaFact]
    public async Task The_cobrador_expenses_are_discounted_from_his_corte()
    {
        using var db = new TestDb();
        await SeedAsync(db, Admin, Jose);
        var gastos = GastosTests.Directory(db);
        // José pagó $50 de cloro con lo que cobró; el gasto de Ana sale de la caja, no de un corte.
        Assert.True((await gastos.RegisterAsync(Jose, null, "Cloro para el tanque", "50", DateOnly.FromDateTime(DateTime.Today), null)).Success);
        Assert.True((await gastos.RegisterAsync(Admin, null, "Refacción de la bomba", "80", DateOnly.FromDateTime(DateTime.Today), null)).Success);

        var vm = Create(db, Admin);
        await vm.RefreshAsync();
        var jose = vm.Cortes.Single(c => c.Nombre == "José Martínez");
        Assert.Equal("$250.00", jose.Total);
        Assert.Contains("1 gasto", jose.Detalle);
        Assert.Equal("Por recibir: $400.00 (ya se descontaron $50.00 de gastos)", vm.Resumen);

        vm.SelectedCorte = jose;
        await Task.Delay(100);
        Assert.Equal("250", vm.Counted);
        Assert.Equal("Completa: coincide con el corte.", vm.DiferenciaLabel);
        Assert.Equal("Cobró $300.00 − gastó $50.00 = entrega $250.00.", vm.Desglose);
        Assert.Equal("Cloro para el tanque", Assert.Single(vm.Gastos).Concepto);

        // Si entrega $300 (sin descontar el gasto) sobran $50.
        vm.Counted = "300";
        Assert.Equal("Sobran $50.00: explique en la nota.", vm.DiferenciaLabel);
        vm.Counted = "250";
        await vm.RecibirCommand.ExecuteAsync(null);
        Assert.Equal(["Ana López"], vm.Cortes.Select(c => c.Nombre));

        vm.IsHechas = true;
        await vm.RefreshAsync();
        var entrega = Assert.Single(vm.Entregas);
        Assert.Equal("Completa", entrega.Diferencia);
        Assert.Equal("$250.00", entrega.Esperado);
        Assert.Equal(5000, entrega.Row.Entrega.GastosCents);
        Assert.Single(entrega.Row.Entrega.GastoIds);

        // El gasto ya descontado no vuelve a aparecer en el siguiente corte.
        Assert.Empty(await new EntregasDirectory(db).GastosDelCorteAsync(Admin, Jose.UserId));
    }

    [AvaloniaFact]
    public async Task Spending_more_than_collected_means_paying_him_back()
    {
        using var db = new TestDb();
        await SeedAsync(db, Admin, Jose);
        Assert.True((await GastosTests.Directory(db).RegisterAsync(Jose, null, "Tubo y pegamento", "400", DateOnly.FromDateTime(DateTime.Today), null)).Success);

        var vm = Create(db, Jose);
        await vm.RefreshAsync();
        var corte = Assert.Single(vm.Cortes);
        Assert.Equal("Reponer $100.00", corte.Total);
        Assert.Equal("Le deben reponer $100.00", vm.Resumen);

        var admin = Create(db, Admin);
        await admin.RefreshAsync();
        admin.SelectedCorte = admin.Cortes.Single(c => c.Nombre == "José Martínez");
        await Task.Delay(100);
        Assert.Equal("0", admin.Counted);
        Assert.Equal("Cobró $300.00 − gastó $400.00 = hay que reponerle $100.00.", admin.Desglose);
        await admin.RecibirCommand.ExecuteAsync(null);
        Assert.Contains("hay que reponérselo", admin.Notice);
    }
}
