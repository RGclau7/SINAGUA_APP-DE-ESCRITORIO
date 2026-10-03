using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Sinagua.Core.Auth;
using Sinagua.Core.Connectivity;
using Sinagua.Core.Cuotas;
using Sinagua.Core.Movements;
using Sinagua.Core.Padron;
using Sinagua.Core.Sync;
using Sinagua.Core.Tests;
using Sinagua.Desktop.ViewModels;
using Sinagua.Desktop.Views;

namespace Sinagua.Desktop.Tests;

public class CuotasTests
{
    private static readonly UserSession Admin = new(Guid.NewGuid(), "Ana López", "a@x.mx", Panels.Admin, [Panels.Admin], Guid.NewGuid(), "San Isidro", false);

    public static (CuotasViewModel Vm, CuotasDirectory Cuotas, PadronDirectory Padron) Create(TestDb db, UserSession? session = null)
    {
        var api = new FakeApi { Offline = true };
        var connectivity = new ConnectivityMonitor(api);
        var sync = new SyncService(db, api, []);
        var connection = new ConnectionStatusViewModel(connectivity, sync, new SyncScheduler(sync, connectivity));
        var cuotas = new CuotasDirectory(db);
        return (new CuotasViewModel(cuotas, new MovementVoider(db), session ?? Admin, connection, sync), cuotas, new PadronDirectory(db, new CargoDebts(db)));
    }

    /// <summary>Cuota vigente y tres meses generados.</summary>
    public static async Task SeedAsync(CuotasDirectory cuotas, UserSession session)
    {
        var today = DateTime.Today;
        var start = today.AddMonths(-3);
        Assert.True((await cuotas.CreateCuotaAsync(session, "120", start.Year, start.Month, "Cuota anterior")).Success);
        var current = today.AddMonths(-1);
        Assert.True((await cuotas.CreateCuotaAsync(session, "150", current.Year, current.Month, "Acuerdo de asamblea")).Success);
        var next = today.AddMonths(2);
        Assert.True((await cuotas.CreateCuotaAsync(session, "180", next.Year, next.Month, null)).Success);
        for (var i = -2; i <= 0; i++)
        {
            var month = today.AddMonths(i);
            Assert.True((await cuotas.GenerateAsync(session, month.Year, month.Month)).Success);
        }
    }

    [AvaloniaFact]
    public async Task Registers_cuota_and_generates_the_month_with_preview()
    {
        using var db = new TestDb();
        var (vm, _, padron) = Create(db);
        await PadronTests.SeedAsync(padron);
        await vm.RefreshAsync();
        Assert.Equal("Todavía no se generan cargos. Pulse el botón + para generar los del mes.", vm.Periodos.EmptyMessage);

        // Sin cuota no deja generar y ofrece registrarla.
        await vm.Periodos.NewCommand.ExecuteAsync(null);
        Assert.Contains("No hay una cuota vigente", vm.Periodos.PreviewWarning);
        Assert.False(vm.Periodos.CanGenerateMissing);
        await vm.Periodos.AddCuotaCommand.ExecuteAsync(null);
        Assert.True(vm.IsCuotas);
        Assert.True(vm.Cuotas.IsFormOpen);

        var today = DateTime.Today;
        vm.Cuotas.FormAmount = "150";
        vm.Cuotas.FormMonth = CuotasViewModel.MonthOptions[today.Month - 1];
        vm.Cuotas.FormYear = today.Year;
        await vm.Cuotas.SaveCommand.ExecuteAsync(null);
        Assert.False(vm.Cuotas.IsFormOpen);
        var cuota = Assert.Single(vm.Cuotas.Rows);
        Assert.Equal("$150.00 al mes", cuota.AmountLabel);
        Assert.True(cuota.IsCurrent);

        vm.IsPeriodos = true;
        await vm.Periodos.NewCommand.ExecuteAsync(null);
        Assert.Equal("$150.00 al mes", vm.Periodos.PreviewCuota);
        Assert.Equal("5 familias", vm.Periodos.PreviewMissing);
        Assert.Equal("$750.00", vm.Periodos.PreviewTotal);
        Assert.True(vm.Periodos.CanGenerateMissing);
        await vm.Periodos.GenerateCommand.ExecuteAsync(null);

        Assert.False(vm.Periodos.IsFormOpen);
        Assert.StartsWith("Se generaron 5 cargo(s) de", vm.Periodos.Notice);
        var row = Assert.Single(vm.Periodos.Rows);
        Assert.Equal("5 familias", row.CargosLabel);
        Assert.Equal("$750.00", row.TotalLabel);
        Assert.True(row.IsPending);
    }

    [AvaloniaFact]
    public async Task Month_detail_lists_cargos_and_voids_one_with_reason()
    {
        using var db = new TestDb();
        var (vm, cuotas, padron) = Create(db);
        await PadronTests.SeedAsync(padron);
        await SeedAsync(cuotas, Admin);
        await vm.RefreshAsync();
        Assert.Equal(3, vm.Periodos.Rows.Count);

        vm.Periodos.Selected = vm.Periodos.Rows[0];
        await Wait(() => vm.Periodos.Cargos.Count == 5);
        Assert.True(vm.Periodos.IsDetail);
        Assert.False(vm.Periodos.CanGenerateMissing);

        vm.Periodos.CargoSearch = "torres";
        await Wait(() => vm.Periodos.Cargos.Count == 1);
        vm.Periodos.SelectedCargo = vm.Periodos.Cargos[0];
        Assert.True(vm.Periodos.CanVoid);
        vm.Periodos.VoidReason = "x";
        await vm.Periodos.VoidCargoCommand.ExecuteAsync(null);
        Assert.Equal("El motivo de la anulación es obligatorio (mínimo 5 caracteres).", vm.Periodos.Message);
        vm.Periodos.VoidReason = "Familia exenta por acuerdo";
        await vm.Periodos.VoidCargoCommand.ExecuteAsync(null);
        Assert.StartsWith("Se anuló el cargo de Torres.", vm.Periodos.Notice);
        await Wait(() => vm.Periodos.Cargos.Count == 1 && vm.Periodos.Cargos[0].IsVoided);
        Assert.Equal("1 anulado", vm.Periodos.Rows[0].VoidedLabel);

        // Una familia nueva: el mes ofrece generar el faltante.
        await padron.RegisterFamilyAsync(Admin, new FamilyRegistration(null, "Calle Nueva 1", null, null, null, new HabitanteForm("Nora", "Vega", null, null)));
        await vm.Periodos.RefreshAsync();
        Assert.True(vm.Periodos.CanGenerateMissing);
        Assert.Equal("Generar faltantes", vm.Periodos.SaveLabel);
        await vm.Periodos.GenerateCommand.ExecuteAsync(null);
        Assert.StartsWith("Se generaron 1 cargo(s)", vm.Periodos.Notice);
    }

    [AvaloniaFact]
    public async Task Used_cuota_only_allows_changing_the_note()
    {
        using var db = new TestDb();
        var (vm, cuotas, padron) = Create(db);
        await PadronTests.SeedAsync(padron);
        await SeedAsync(cuotas, Admin);
        await vm.RefreshAsync();

        Assert.Equal(["Programada", "Vigente", "Anterior"], vm.Cuotas.Rows.Select(r => r.IsFuture ? "Programada" : r.IsCurrent ? "Vigente" : "Anterior"));
        vm.Cuotas.Selected = vm.Cuotas.Rows[1];
        Assert.False(vm.Cuotas.CanEditAmount);
        Assert.NotNull(vm.Cuotas.LockedHint);
        vm.Cuotas.FormNote = "Acuerdo de asamblea del 5 de octubre";
        await vm.Cuotas.SaveCommand.ExecuteAsync(null);
        Assert.Equal("Cambios guardados.", vm.Cuotas.Notice?.Replace(" Se enviará cuando haya internet.", ""));

        vm.Cuotas.Selected = vm.Cuotas.Rows[0];
        Assert.True(vm.Cuotas.CanEditAmount);
    }

    [AvaloniaFact]
    public async Task Screen_renders_with_tabs()
    {
        using var db = new TestDb();
        var (vm, cuotas, padron) = Create(db);
        await PadronTests.SeedAsync(padron);
        await SeedAsync(cuotas, Admin);
        await vm.RefreshAsync();
        var window = new Window { Content = new CuotasView { DataContext = vm }, Width = 1200, Height = 760 };
        window.Show();
        Dispatcher.UIThread.RunJobs();

        Assert.NotNull(window.GetVisualDescendants().OfType<PeriodosView>().FirstOrDefault());
        vm.IsCuotas = true;
        Dispatcher.UIThread.RunJobs();
        Assert.NotNull(window.GetVisualDescendants().OfType<CuotasListView>().FirstOrDefault());
    }

    private static async Task Wait(Func<bool> condition)
    {
        for (var i = 0; i < 50 && !condition(); i++)
        {
            await Task.Delay(10);
            Dispatcher.UIThread.RunJobs();
        }
        Assert.True(condition());
    }
}
