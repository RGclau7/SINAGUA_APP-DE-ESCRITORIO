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
}
