using Avalonia.Headless.XUnit;
using Microsoft.EntityFrameworkCore;
using Sinagua.Core.Auth;
using Sinagua.Core.Comunidad;
using Sinagua.Core.Connectivity;
using Sinagua.Core.Gastos;
using Sinagua.Core.Movements;
using Sinagua.Core.Sync;
using Sinagua.Core.Tests;
using Sinagua.Desktop.ViewModels;

namespace Sinagua.Desktop.Tests;

/// <summary>Fase 3: el cobrador registra salidas; sobre el tope necesita el código del administrador.</summary>
public class CobradorSalidasTests
{
    private static readonly Guid Community = Guid.NewGuid();
    private static readonly UserSession Admin = new(Guid.NewGuid(), "Lupita Admin", "a@x.mx", Panels.Admin, [Panels.Admin], Community, "San Isidro", false);
    private static readonly UserSession Cobrador = new(Guid.NewGuid(), "Juan Cobrador", "c@x.mx", Panels.Cobrador, [Panels.Cobrador], Community, "San Isidro", false);

    private static async Task<(GastosViewModel Vm, FakeApi Api)> CobradorAsync(TestDb db, long? tope, bool offline = false)
    {
        await IngresosTests.SeedAsync(db, Admin); // fondos con dinero
        var ajustes = new AjustesDirectory(db);
        await using (var ctx = db.CreateDbContext())
        {
            ctx.Add(new LocalAjustes { Id = Community, TopeEgresoCents = tope, DiasPago = [1, 2, 3] });
            await ctx.SaveChangesAsync();
        }
        var api = new FakeApi { Offline = offline, AutorizacionCodigo = "482913" };
        var connectivity = new ConnectivityMonitor(api);
        var sync = new SyncService(db, api, []);
        var connection = new ConnectionStatusViewModel(connectivity, sync, new SyncScheduler(sync, connectivity));
        var vm = new GastosViewModel(GastosTests.Directory(db), new MovementVoider(db), Cobrador, connection, sync, api);
        await vm.RefreshAsync();
        vm.NewGastoCommand.Execute(null);
        vm.FormFondo = vm.FondoOptions.First(f => f.Name == "Baños comunitarios");
        vm.FormConcepto = "Refacción";
        return (vm, api);
    }

    private static async Task<List<LocalGasto>> GastosAsync(TestDb db)
    {
        await using var ctx = db.CreateDbContext();
        return await ctx.Set<LocalGasto>().AsNoTracking().ToListAsync();
    }

    [AvaloniaFact]
    public async Task Under_the_limit_works_offline_without_code()
    {
        using var db = new TestDb();
        var (vm, _) = await CobradorAsync(db, tope: 20000, offline: true);
        vm.FormAmount = "200";
        Assert.False(vm.NeedsAuthorization);

        await vm.SaveCommand.ExecuteAsync(null);

        Assert.False(vm.IsFormOpen);
        var gasto = (await GastosAsync(db)).Single(g => g.Concepto == "Refacción");
        Assert.Null(gasto.AutorizacionId);
        Assert.Equal(Cobrador.UserId, gasto.RecordedBy);
        Assert.False(vm.CanVoid); // el cobrador no anula
    }

    [AvaloniaFact]
    public async Task Over_the_limit_without_code_asks_for_it_and_saves_nothing()
    {
        using var db = new TestDb();
        var (vm, api) = await CobradorAsync(db, tope: 20000);
        vm.FormAmount = "250";
        Assert.True(vm.NeedsAuthorization);
        Assert.Contains("Pasa del tope de $200.00", vm.AuthorizationHint);

        await vm.SaveCommand.ExecuteAsync(null);

        Assert.True(FormAlertViewModel.Current.IsOpen);
        Assert.Contains(FormAlertViewModel.Current.Issues, i => i.Text.Contains("código"));
        FormAlertViewModel.Current.CloseCommand.Execute(null);
        Assert.DoesNotContain(await GastosAsync(db), g => g.Concepto == "Refacción");
        Assert.Empty(api.Redeemed);
    }

    [AvaloniaFact]
    public async Task Wrong_code_is_rejected_and_the_right_one_saves_with_the_authorization()
    {
        using var db = new TestDb();
        var (vm, api) = await CobradorAsync(db, tope: 20000);
        vm.FormAmount = "250";

        vm.FormCodigo = "111111";
        await vm.SaveCommand.ExecuteAsync(null);
        Assert.Equal("El código de autorización no es correcto o ya se usó.", vm.Message);
        FormAlertViewModel.Current.CloseCommand.Execute(null);
        Assert.DoesNotContain(await GastosAsync(db), g => g.Concepto == "Refacción");

        vm.FormCodigo = "482 913";
        await vm.SaveCommand.ExecuteAsync(null);

        var redeemed = Assert.Single(api.Redeemed);
        Assert.Equal(25000, redeemed.AmountCents);
        var gasto = (await GastosAsync(db)).Single(g => g.Concepto == "Refacción");
        Assert.Equal(redeemed.GastoId, gasto.Id);
        Assert.NotNull(gasto.AutorizacionId);
        Assert.Contains("Lo autorizó Lupita Admin", vm.Notice);
    }

    [AvaloniaFact]
    public async Task Over_the_limit_offline_explains_that_internet_is_needed()
    {
        using var db = new TestDb();
        var (vm, _) = await CobradorAsync(db, tope: 20000, offline: true);
        vm.FormAmount = "250";
        vm.FormCodigo = "482913";

        await vm.SaveCommand.ExecuteAsync(null);

        Assert.Contains("se necesita internet", vm.Message);
        FormAlertViewModel.Current.CloseCommand.Execute(null);
        Assert.DoesNotContain(await GastosAsync(db), g => g.Concepto == "Refacción");
    }

    [AvaloniaFact]
    public async Task Admin_sets_the_limit_and_never_needs_a_code()
    {
        using var db = new TestDb();
        var ajustes = new AjustesDirectory(db);
        await using (var ctx = db.CreateDbContext())
        {
            ctx.Add(new LocalAjustes { Id = Community, DiasPago = [1, 2, 3], Paquetes = [new Paquete("p1", "Paquete 1", 1, 15000)] });
            await ctx.SaveChangesAsync();
        }

        var result = await ajustes.UpdateAsync(Admin, "", 1, [1, 2, 3], true, "0", 3, "500");
        Assert.True(result.Success, result.Error);
        Assert.Equal(50000, (await ajustes.GetAsync()).TopeEgresoCents);
        Assert.False(GastosDirectory.NeedsAuthorization(Admin, 50000, 900000));
        Assert.True(GastosDirectory.NeedsAuthorization(Cobrador, 50000, 50001));
        Assert.False(GastosDirectory.NeedsAuthorization(Cobrador, 50000, 50000));

        Assert.True((await ajustes.UpdateAsync(Admin, "", 1, [1, 2, 3], true, "0", 3, "")).Success);
        Assert.Null((await ajustes.GetAsync()).TopeEgresoCents);
    }

    [AvaloniaFact]
    public async Task Admin_generates_a_code_to_dictate()
    {
        var api = new FakeApi();
        var vm = new AutorizacionesViewModel(api);
        await vm.RefreshAsync();
        Assert.Contains("$500.00", vm.TopeLabel);

        vm.NewCommand.Execute(null);
        Assert.Equal("Juan Pérez Gómez", vm.FormCobrador?.Name);
        await vm.GenerateCommand.ExecuteAsync(null); // falta el monto
        Assert.True(FormAlertViewModel.Current.IsOpen);
        FormAlertViewModel.Current.CloseCommand.Execute(null);

        vm.FormMonto = "1200";
        vm.FormMotivo = "Bomba";
        await vm.GenerateCommand.ExecuteAsync(null);

        Assert.Equal(120000, Assert.Single(api.AutorizacionesCreadas).MaxAmountCents);
        Assert.Equal("482 913", vm.CodeText);
        Assert.Contains("WhatsApp", vm.CodeHelp);
        Assert.Equal("Vigente", Assert.Single(vm.Rows).EstadoLabel);
    }
}
