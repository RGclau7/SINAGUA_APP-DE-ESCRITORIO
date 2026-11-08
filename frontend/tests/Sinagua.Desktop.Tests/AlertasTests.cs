using Avalonia.Headless.XUnit;
using Sinagua.Core.Alertas;
using Sinagua.Core.Auth;
using Sinagua.Core.Entregas;
using Sinagua.Core.Sync;
using Sinagua.Core.Tests;
using Sinagua.Desktop.ViewModels;

namespace Sinagua.Desktop.Tests;

public class AlertasTests
{
    private static readonly UserSession Admin = new(Guid.NewGuid(), "Ana López", "a@x.mx", Panels.Admin, [Panels.Admin], Guid.NewGuid(), "San Isidro", false);

    /// <summary>Una entrega con faltante y un gasto sin comprobante.</summary>
    public static async Task SeedAsync(TestDb db, UserSession admin)
    {
        await EntregasTests.SeedAsync(db, admin, EntregasTests.Jose);
        Assert.True((await new EntregasDirectory(db).RecibirAsync(admin, EntregasTests.Jose.UserId, "250", "Faltó un billete")).Success);
        await IngresosTests.SeedAsync(db, admin);
        await GastosTests.SeedAsync(db, admin);
    }

    [AvaloniaFact]
    public async Task Lists_what_to_review_and_goes_to_its_screen()
    {
        using var db = new TestDb();
        await SeedAsync(db, Admin);
        var went = new List<string>();
        var vm = new AlertasViewModel(new AlertasDirectory(db), Admin, new SyncService(db, new FakeApi { Offline = true }, []), went.Add);
        await vm.RefreshAsync();

        Assert.Equal("Faltaron $50.00 en la entrega de José Martínez", vm.Rows[0].Titulo);
        Assert.True(vm.Rows[0].IsGrave);
        Assert.Contains(vm.Rows, r => r.Titulo == "Gasto sin comprobante: Papel y jabón para los baños");
        Assert.Equal("1 grave · 1 aviso", vm.Resumen);

        vm.GoCommand.Execute(vm.Rows[0]);
        Assert.Equal([ModuleViewModel.EntregasKey], went);
    }

    [AvaloniaFact]
    public async Task Nothing_to_review_says_so_and_cobrador_cannot_see_alerts()
    {
        using var db = new TestDb();
        var vm = new AlertasViewModel(new AlertasDirectory(db), Admin, new SyncService(db, new FakeApi { Offline = true }, []));
        await vm.RefreshAsync();

        Assert.Equal("Todo en orden: no hay nada que revisar.", vm.EmptyMessage);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => new AlertasDirectory(db).ListAsync(EntregasTests.Jose));
    }

    [AvaloniaFact]
    public async Task A_rejected_change_that_was_fixed_later_is_not_an_alert()
    {
        using var db = new TestDb();
        var id = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        await using (var ctx = db.CreateDbContext())
        {
            ctx.Outbox.Add(new Sinagua.Core.Data.OutboxMessage { Sequence = 1, Entity = "ajustes", EntityId = id, Op = Sinagua.Core.Data.SyncOp.Update, PayloadJson = "{}",
                OccurredAt = now, Status = Sinagua.Core.Data.OutboxStatus.Rejected, RejectionMessage = "Ponga la cuota al mes de «Paquete 1».", ProcessedAt = now });
            await ctx.SaveChangesAsync();
        }
        var directory = new AlertasDirectory(db);
        var grave = Assert.Single(await directory.ListAsync(Admin));
        Assert.Equal("Un cambio no se guardó en el servidor", grave.Titulo);
        Assert.Contains("corrija lo que dice el motivo y vuelva a guardar", grave.Detalle);

        await using (var ctx = db.CreateDbContext())
        {
            ctx.Outbox.Add(new Sinagua.Core.Data.OutboxMessage { Sequence = 2, Entity = "ajustes", EntityId = id, Op = Sinagua.Core.Data.SyncOp.Update, PayloadJson = "{}",
                OccurredAt = now, Status = Sinagua.Core.Data.OutboxStatus.Accepted, ProcessedAt = now });
            await ctx.SaveChangesAsync();
        }
        Assert.Empty(await directory.ListAsync(Admin));
    }
}
