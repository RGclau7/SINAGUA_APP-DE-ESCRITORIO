using Avalonia.Headless.XUnit;
using Sinagua.Core.Auth;
using Sinagua.Core.Connectivity;
using Sinagua.Core.Gastos;
using Sinagua.Core.Movements;
using Sinagua.Core.Sync;
using Sinagua.Core.Tests;
using Sinagua.Desktop.ViewModels;

namespace Sinagua.Desktop.Tests;

public class GastosTests
{
    private static readonly UserSession Admin = new(Guid.NewGuid(), "Ana López", "a@x.mx", Panels.Admin, [Panels.Admin], Guid.NewGuid(), "San Isidro", false);

    internal static GastosViewModel Create(TestDb db)
    {
        var api = new FakeApi { Offline = true };
        var connectivity = new ConnectivityMonitor(api);
        var sync = new SyncService(db, api, []);
        var connection = new ConnectionStatusViewModel(connectivity, sync, new SyncScheduler(sync, connectivity));
        return new GastosViewModel(Directory(db), new MovementVoider(db), Admin, connection, sync);
    }

    internal static GastosDirectory Directory(TestDb db) => new(db, new ComprobanteStore(Path.Combine(Path.GetTempPath(), "sinagua-comprobantes-test")));

    public static async Task SeedAsync(TestDb db, UserSession session)
    {
        var gastos = Directory(db);
        var banos = (await gastos.FondosAsync(session)).First(f => f.Name == "Baños comunitarios").Id;
        await gastos.RegisterAsync(session, banos, "Papel y jabón para los baños", "95", gastos.Today.AddDays(-3), null);
    }

    [AvaloniaFact]
    public async Task Register_from_a_fund_attach_later_and_void()
    {
        using var db = new TestDb();
        await IngresosTests.SeedAsync(db, Admin);
        var vm = Create(db);
        await vm.RefreshAsync();

        Assert.Equal(["Todos los fondos", "Cuotas del agua", "Baños comunitarios", "Renta del salón"], vm.Fondos.Select(f => f.Name));
        vm.SelectedFondo = vm.Fondos[2];
        await vm.RefreshAsync();

        vm.NewGastoCommand.Execute(null);
        Assert.True(vm.IsNuevo);
        Assert.Equal("Baños comunitarios · hay $305.00", vm.FormFondo!.Label);
        vm.FormConcepto = "Papel";
        vm.FormAmount = "400";
        await vm.SaveCommand.ExecuteAsync(null);
        Assert.Equal("En Baños comunitarios solo hay $305.00; no alcanza para este gasto.", vm.Message);

        vm.FormAmount = "100";
        await vm.SaveCommand.ExecuteAsync(null);
        Assert.False(vm.IsFormOpen);
        Assert.Equal("$205.00", vm.Fondos[2].Saldo);
        Assert.True(vm.Rows[0].SinComprobante);

        vm.Selected = vm.Rows[0];
        var ticket = Path.Combine(Path.GetTempPath(), $"ticket-{Guid.NewGuid()}.png");
        File.WriteAllBytes(ticket, [137, 80, 78, 71]);
        await vm.UseComprobanteAsync(ticket);
        Assert.Equal("Comprobante por subir", vm.Rows[0].ComprobanteLabel);

        vm.Selected = vm.Rows[0];
        vm.VoidReason = "Fue otra compra";
        await vm.VoidCommand.ExecuteAsync(null);
        Assert.Equal("$305.00", vm.Fondos[2].Saldo);
        Assert.True(vm.Rows[0].IsVoided);
    }
}
