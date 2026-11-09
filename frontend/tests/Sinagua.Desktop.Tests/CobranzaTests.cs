using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Sinagua.Core.Auth;
using Sinagua.Core.Cobradores;
using Sinagua.Core.Cobranza;
using Sinagua.Core.Connectivity;
using Sinagua.Core.Cuotas;
using Sinagua.Core.Data;
using Sinagua.Core.Movements;
using Sinagua.Core.Padron;
using Sinagua.Core.Sync;
using Sinagua.Core.Tests;
using Sinagua.Desktop.ViewModels;
using Sinagua.Desktop.Views;

namespace Sinagua.Desktop.Tests;

public class CobranzaTests
{
    private static readonly UserSession Admin = new(Guid.NewGuid(), "Ana López", "a@x.mx", Panels.Admin, [Panels.Admin], Guid.NewGuid(), "San Isidro", false);

    /// <summary>Padrón de ejemplo, dos meses de cuota y una multa a Torres.</summary>
    public static async Task SeedAsync(TestDb db, UserSession admin)
    {
        await using (var ctx = db.CreateDbContext())
        {
            if (await ctx.GetSettingAsync(SettingKeys.ReceiptPrefix) is null)
            {
                await ctx.SetSettingAsync(SettingKeys.ReceiptPrefix, "E01");
                await ctx.SaveChangesAsync();
            }
        }
        var padron = new PadronDirectory(db, new CargoDebts(db));
        await PadronTests.SeedAsync(padron);
        var cuotas = new CuotasDirectory(db);
        var today = DateTime.Today;
        var previous = today.AddMonths(-1);
        Assert.True((await cuotas.AssignMonthAsync(admin, previous.Year, previous.Month, "150")).Success);
        Assert.True((await cuotas.AssignMonthAsync(admin, today.Year, today.Month, "150")).Success);
        var torres = (await padron.ListFamiliasAsync(admin, "torres")).Rows[0].Familia.Id;
        Assert.True((await cuotas.CreateMultasAsync(admin, [torres], "No asistió a la faena", "100", today.Year, today.Month)).Success);
    }

    internal static (CobranzaViewModel Vm, CobranzaDirectory Dir) Create(TestDb db, UserSession session)
    {
        var api = new FakeApi { Offline = true };
        var connectivity = new ConnectivityMonitor(api);
        var sync = new SyncService(db, api, []);
        var connection = new ConnectionStatusViewModel(connectivity, sync, new SyncScheduler(sync, connectivity));
        var dir = new CobranzaDirectory(db, new FolioService(db));
        return (new CobranzaViewModel(dir, new MovementVoider(db), session, connection, sync), dir);
    }

    [AvaloniaFact]
    public async Task Search_domicilio_mark_cells_and_get_receipt()
    {
        using var db = new TestDb();
        await SeedAsync(db, Admin);
        var (vm, _) = Create(db, Admin);
        await vm.RefreshAsync();
        Assert.Equal(4, vm.Cobrar.Rows.Count); // la casa compartida aparece una vez

        vm.Cobrar.Search = "camino al salto";
        await Wait(() => vm.Cobrar.Rows.Count == 1);
        var torres = vm.Cobrar.Rows[0];
        Assert.Equal("Debe $400.00", torres.Adeudo);
        Assert.StartsWith("2 periodos y 1 multa · desde ", torres.Detalle);

        vm.Cobrar.Selected = torres;
        // Dos meses (el actual con su multa en el mismo recuadro) y 3 meses que se pueden adelantar.
        await Wait(() => vm.Cobrar.Cells.Count == 5);
        Assert.Equal("Cobrar a Ramón Torres", vm.Cobrar.FormTitle);
        Assert.False(vm.Cobrar.PayCommand.CanExecute(null));
        Assert.False(vm.Cobrar.Cells[0].HasMulta);
        var conMulta = vm.Cobrar.Cells[1];
        Assert.True(conMulta.HasMulta);
        Assert.Equal("$250.00", conMulta.Amount);
        Assert.Equal("+ multa $100.00", conMulta.MultaLabel);
        Assert.Equal("Cuota $150.00 + multa $100.00 (No asistió a la faena)", conMulta.Detail);
        Assert.All(vm.Cobrar.Cells.Skip(2), c => Assert.True(c.IsAdvance));

        // Sin pagos parciales: al marcar el mes se paga también su multa.
        conMulta.IsChecked = true;
        Assert.Equal("Cobrar $250.00", vm.Cobrar.PayLabel);
        await vm.Cobrar.PayCommand.ExecuteAsync(null);

        Assert.True(vm.Cobrar.IsReceipt);
        Assert.Equal("Recibo E01-000001", vm.Cobrar.FormTitle);
        Assert.Equal("$250.00", vm.Cobrar.Recibo!.Total);
        Assert.Equal(2, vm.Cobrar.Recibo.Lines.Count);
        Assert.Equal("Debe $150.00", vm.Cobrar.Rows[0].Adeudo);

        // Al volver a abrirla, lo pagado aparece con su folio (mes y multa juntos) y no se puede marcar.
        vm.Cobrar.CloseFormCommand.Execute(null);
        vm.Cobrar.Selected = vm.Cobrar.Rows[0];
        await Wait(() => vm.Cobrar.Cells.Count == 5);
        Assert.False(vm.Cobrar.Cells[1].CanPay);
        Assert.True(vm.Cobrar.Cells[1].HasMulta);
        Assert.Equal("Pagado · E01-000001", vm.Cobrar.Cells[1].Status);
        vm.Cobrar.ToggleAllCommand.Execute(null);
        Assert.Equal("Cobrar $150.00", vm.Cobrar.PayLabel);

        // Recibos: el administrador lo anula y vuelve a quedar por pagar.
        vm.IsRecibos = true;
        var recibo = Assert.Single(vm.Recibos.Rows);
        vm.Recibos.Selected = recibo;
        Assert.True(vm.Recibos.CanVoid);
        vm.Recibos.VoidReason = "Se cobró a la familia equivocada";
        await vm.Recibos.VoidCommand.ExecuteAsync(null);
        Assert.StartsWith("Se anuló el recibo E01-000001", vm.Recibos.Notice);
        Assert.True(vm.Recibos.Rows[0].IsVoided);
        Assert.Equal("Debe $400.00", vm.Cobrar.Rows[0].Adeudo);
    }

    [AvaloniaFact]
    public async Task Cobrador_collects_any_titular_and_cannot_void()
    {
        using var db = new TestDb();
        await SeedAsync(db, Admin);
        var jose = new UserSession(Guid.NewGuid(), "José Martínez", "j@x.mx", Panels.Cobrador, [Panels.Cobrador], Admin.CommunityId, "San Isidro", false);
        await using (var ctx = db.CreateDbContext())
        {
            ctx.Users.Add(new Sinagua.Core.Users.LocalUser { Id = jose.UserId, Name = jose.Name, Email = jose.Email, Role = Panels.Cobrador, IsActive = true });
            await ctx.SaveChangesAsync();
        }
        var asignaciones = new AsignacionesDirectory(db);
        var pozo = (await asignaciones.ViviendasAsync(Admin, "pozo")).Single();
        await asignaciones.AssignAsync(Admin, jose.UserId, [pozo.Vivienda.Id]);

        var (vm, _) = Create(db, jose);
        await vm.RefreshAsync();
        // La gente va con el cobrador: ve a todos los titulares (la casa compartida, una vez).
        Assert.Equal(4, vm.Cobrar.Rows.Count);

        vm.Cobrar.Selected = vm.Cobrar.Rows.First(r => r.Titular == "Juana Pérez Gómez");
        await Wait(() => vm.Cobrar.Cells.Count == 5);
        vm.Cobrar.ToggleAllCommand.Execute(null);
        await vm.Cobrar.PayCommand.ExecuteAsync(null);
        Assert.Equal("Cobró: José Martínez", vm.Cobrar.Recibo!.Cobrador);

        vm.IsRecibos = true;
        vm.Recibos.Selected = vm.Recibos.Rows.Single();
        Assert.False(vm.Recibos.CanVoid);
    }

    [AvaloniaFact]
    public async Task Screen_renders_the_grid()
    {
        using var db = new TestDb();
        await SeedAsync(db, Admin);
        var (vm, _) = Create(db, Admin);
        await vm.RefreshAsync();
        var window = new Window { Content = new CobranzaView { DataContext = vm }, Width = 1300, Height = 760 };
        window.Show();
        vm.Cobrar.Selected = vm.Cobrar.Rows.First(r => r.Familia == "Torres");
        await Wait(() => vm.Cobrar.Cells.Count == 5);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(5, window.GetVisualDescendants().OfType<Avalonia.Controls.Primitives.ToggleButton>().Count(t => t.Classes.Contains("cell")));
    }

    private static async Task Wait(Func<bool> condition)
    {
        for (var i = 0; i < 100 && !condition(); i++)
        {
            await Task.Delay(10);
            Dispatcher.UIThread.RunJobs();
        }
        Assert.True(condition());
    }
}
