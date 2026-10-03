using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Sinagua.Core.Auth;
using Sinagua.Core.Cobradores;
using Sinagua.Core.Connectivity;
using Sinagua.Core.Cuotas;
using Sinagua.Core.Padron;
using Sinagua.Core.Sync;
using Sinagua.Core.Tests;
using Sinagua.Core.Users;
using Sinagua.Desktop.ViewModels;
using Sinagua.Desktop.Views;

namespace Sinagua.Desktop.Tests;

public class CobradoresTests
{
    private static readonly UserSession Admin = new(Guid.NewGuid(), "Ana López", "a@x.mx", Panels.Admin, [Panels.Admin], Guid.NewGuid(), "San Isidro", false);

    public static readonly Guid Jose = Guid.NewGuid();
    public static readonly Guid Rosa = Guid.NewGuid();

    public static async Task SeedCobradoresAsync(TestDb db)
    {
        await using var ctx = db.CreateDbContext();
        ctx.Users.Add(new LocalUser { Id = Jose, Name = "José Martínez Ruiz", Phone = "4152223344", Email = "jose@x.mx", Role = Panels.Cobrador, IsActive = true });
        ctx.Users.Add(new LocalUser { Id = Rosa, Name = "Rosa Luna", Phone = "4153334455", Email = "rosa@x.mx", Role = Panels.Cobrador, IsActive = true });
        await ctx.SaveChangesAsync();
    }

    private static (CobradoresViewModel Vm, AsignacionesDirectory Dir, PadronDirectory Padron, SyncService Sync) Create(TestDb db)
    {
        var api = new FakeApi { Offline = true };
        var connectivity = new ConnectivityMonitor(api);
        var sync = new SyncService(db, api, []);
        var connection = new ConnectionStatusViewModel(connectivity, sync, new SyncScheduler(sync, connectivity));
        var dir = new AsignacionesDirectory(db);
        return (new CobradoresViewModel(dir, Admin, connection, sync), dir, new PadronDirectory(db, new NoDebts()), sync);
    }

    [AvaloniaFact]
    public async Task Admin_assigns_viviendas_to_a_cobrador_and_moves_them()
    {
        using var db = new TestDb();
        await SeedCobradoresAsync(db);
        var (vm, _, padron, _) = Create(db);
        await PadronTests.SeedAsync(padron);
        await vm.RefreshAsync();
        Assert.Equal(["José Martínez Ruiz", "Rosa Luna"], vm.Rows.Select(r => r.Name));

        vm.Selected = vm.Rows[0];
        await Wait(() => vm.Options.Count == 4);
        Assert.True(vm.IsFormOpen);
        Assert.Equal("José Martínez Ruiz", vm.FormTitle);
        Assert.False(vm.AssignCommand.CanExecute(null));

        vm.Options[0].IsChecked = true;
        vm.Options[1].IsChecked = true;
        Assert.Equal("Asignar 2 vivienda(s)", vm.AssignLabel);
        await vm.AssignCommand.ExecuteAsync(null);
        Assert.StartsWith("Se asignaron 2 vivienda(s) a José Martínez Ruiz.", vm.Notice);
        await Wait(() => vm.Assigned.Count == 2 && vm.Options.Count == 2);
        Assert.Equal("2 viviendas", vm.Rows[0].ViviendasLabel);

        // Quitar una y pasar el resto a Rosa.
        await vm.EndCommand.ExecuteAsync(vm.Assigned[0]);
        await Wait(() => vm.Assigned.Count == 1);
        vm.ReassignTo = vm.OtherCobradores.Single();
        await vm.ReassignCommand.ExecuteAsync(null);
        Assert.StartsWith("1 vivienda(s) pasaron a otro cobrador.", vm.Notice);
        Assert.Equal("Sin viviendas", vm.Rows[0].ViviendasLabel);
        Assert.Equal("1 vivienda", vm.Rows[1].ViviendasLabel);

        // Con "Solo viviendas sin cobrador" apagado aparece de quién es cada una.
        vm.FormCobrador = vm.Rows[0];
        vm.OnlyWithoutCobrador = false;
        await Wait(() => vm.Options.Count == 4);
        Assert.Contains(vm.Options, o => o.Current == "Ahora: Rosa Luna");
    }

    [AvaloniaFact]
    public async Task Plus_button_asks_for_the_cobrador_first()
    {
        using var db = new TestDb();
        await SeedCobradoresAsync(db);
        var (vm, _, padron, _) = Create(db);
        await PadronTests.SeedAsync(padron);
        await vm.RefreshAsync();

        vm.NewCommand.Execute(null);
        await Wait(() => vm.Options.Count == 4);
        Assert.Equal("Asignar viviendas", vm.FormTitle);
        Assert.False(vm.HasCobrador);
        vm.Options[0].IsChecked = true;
        await vm.AssignCommand.ExecuteAsync(null);
        Assert.Equal("Elija el cobrador.", vm.Message);
    }

    [AvaloniaFact]
    public async Task Cobrador_sees_only_his_viviendas()
    {
        using var db = new TestDb();
        await SeedCobradoresAsync(db);
        var (_, dir, padron, sync) = Create(db);
        await PadronTests.SeedAsync(padron);
        var viviendas = await dir.ViviendasAsync(Admin);
        await dir.AssignAsync(Admin, Jose, [viviendas[0].Vivienda.Id, viviendas[1].Vivienda.Id]);
        var cuotas = new CuotasDirectory(db);
        await cuotas.CreateCuotaAsync(Admin, "150", DateTime.Today.Year, DateTime.Today.Month, null);
        await cuotas.GenerateAsync(Admin, DateTime.Today.Year, DateTime.Today.Month);

        var jose = new UserSession(Jose, "José Martínez Ruiz", "jose@x.mx", Panels.Cobrador, [Panels.Cobrador], Admin.CommunityId, "San Isidro", false);
        var vm = new MisViviendasViewModel(dir, jose, sync);
        await vm.RefreshAsync();
        Assert.Equal(2, vm.Rows.Count);
        Assert.Equal("Página 1 de 1 · 2 viviendas", vm.PageLabel);
        var pozo = vm.Rows.Single(r => r.Address == "Calle del Pozo 3, Centro");
        Assert.Equal("Pérez Gómez, Ramírez Pérez", pozo.FamiliasLabel);
        Assert.Equal("$300.00", pozo.PendingLabel);
        vm.Selected = pozo;
        Assert.True(vm.IsDetailOpen);
        Assert.Equal("1 pendiente · $150.00", pozo.Familias[0].Pending);
        Assert.Equal("415 555 1201", pozo.Familias[0].Phone);

        var rosa = new MisViviendasViewModel(dir, jose with { UserId = Rosa }, sync);
        await rosa.RefreshAsync();
        Assert.Empty(rosa.Rows);
        Assert.StartsWith("Todavía no tiene viviendas asignadas.", rosa.EmptyMessage);
    }

    [AvaloniaFact]
    public async Task Screens_render()
    {
        using var db = new TestDb();
        await SeedCobradoresAsync(db);
        var (vm, _, padron, _) = Create(db);
        await PadronTests.SeedAsync(padron);
        await vm.RefreshAsync();
        var window = new Window { Content = new CobradoresView { DataContext = vm }, Width = 1200, Height = 760 };
        window.Show();
        vm.Selected = vm.Rows[0];
        await Wait(() => vm.Options.Count == 4);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(4, window.GetVisualDescendants().OfType<CheckBox>().Count(c => c.DataContext is ViviendaOptionViewModel));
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
