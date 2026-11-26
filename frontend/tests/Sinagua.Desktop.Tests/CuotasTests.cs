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
        var padron = new PadronDirectory(db, new CargoDebts(db));
        return (new CuotasViewModel(cuotas, new MovementVoider(db), padron, session ?? Admin, connection, sync), cuotas, padron);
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
    public async Task Assigns_the_month_cuota_with_its_amount()
    {
        using var db = new TestDb();
        var (vm, _, padron) = Create(db);
        await PadronTests.SeedAsync(padron);
        await vm.RefreshAsync();
        Assert.Equal("Todavía no hay periodos. Se generan solos según \"Cómo se cobra\".", vm.Periodos.EmptyMessage);

        // Sin cuota previa el monto viene vacío; al escribirlo se ve el total.
        await vm.Periodos.NewCommand.ExecuteAsync(null);
        Assert.Equal("Asignar cuota del mes", vm.Periodos.FormTitle);
        Assert.Equal("", vm.Periodos.FormAmount);
        Assert.False(vm.Periodos.CanGenerateMissing);
        vm.Periodos.FormAmount = "150";
        Assert.True(vm.Periodos.CanGenerateMissing);
        Assert.Equal("4 familias", vm.Periodos.PreviewMissing);
        Assert.Equal("$600.00", vm.Periodos.PreviewTotal);
        Assert.Equal("Asignar a 4 familias", vm.Periodos.SaveLabel);
        await vm.Periodos.GenerateCommand.ExecuteAsync(null);

        Assert.False(vm.Periodos.IsFormOpen);
        Assert.StartsWith("Se generaron 4 cargo(s) de", vm.Periodos.Notice);
        var row = Assert.Single(vm.Periodos.Rows);
        Assert.Equal("$150.00 por familia", row.AmountLabel);
        Assert.Equal("$600.00", row.TotalLabel);

        // El mes siguiente propone $150 y se puede cambiar: aplica desde ese mes.
        var next = DateTime.Today.AddMonths(1);
        await vm.Periodos.NewCommand.ExecuteAsync(null);
        vm.Periodos.FormMonth = CuotasViewModel.MonthOptions[next.Month - 1];
        vm.Periodos.FormYear = next.Year;
        await Wait(() => vm.Periodos.FormAmount == "150");
        vm.Periodos.FormAmount = "180";
        await vm.Periodos.GenerateCommand.ExecuteAsync(null);
        Assert.Equal(["$180.00 por familia", "$150.00 por familia"], vm.Periodos.Rows.Select(r => r.AmountLabel));
        Assert.Equal(2, vm.Cuotas.Rows.Count);

        // Un mes ya asignado: el monto queda fijo.
        await vm.Periodos.NewCommand.ExecuteAsync(null);
        vm.Periodos.FormMonth = CuotasViewModel.MonthOptions[DateTime.Today.Month - 1];
        vm.Periodos.FormYear = DateTime.Today.Year;
        await Wait(() => vm.Periodos.AmountFixed);
        Assert.Contains("ya tienen su cuota", vm.Periodos.PreviewWarning);
    }

    [AvaloniaFact]
    public async Task Multas_are_assigned_to_chosen_families_and_voided()
    {
        using var db = new TestDb();
        var (vm, _, padron) = Create(db);
        await PadronTests.SeedAsync(padron);
        await vm.RefreshAsync();
        vm.IsMultas = true;
        Assert.Equal("No hay multas. Pulse el botón + para asignar una.", vm.Multas.EmptyMessage);

        await vm.Multas.NewCommand.ExecuteAsync(null);
        Assert.Equal(5, vm.Multas.Familias.Count);
        vm.Multas.FamiliaSearch = "torres";
        Assert.Single(vm.Multas.Familias);
        vm.Multas.Familias[0].IsChecked = true;
        vm.Multas.FamiliaSearch = "perez";
        Assert.Equal(2, vm.Multas.Familias.Count);
        vm.Multas.Familias[0].IsChecked = true;
        Assert.Equal("Asignar a 2 familias", vm.Multas.SaveLabel);

        await vm.Multas.SaveCommand.ExecuteAsync(null);
        Assert.Equal("Escriba el motivo de la multa.", vm.Multas.Message);
        vm.Multas.FormDescription = "No asistió a la faena";
        vm.Multas.FormAmount = "100";
        await vm.Multas.SaveCommand.ExecuteAsync(null);
        Assert.StartsWith("Multa de $100.00 asignada a 2 familias.", vm.Multas.Notice);
        Assert.Equal(2, vm.Multas.Rows.Count);
        Assert.All(vm.Multas.Rows, r => Assert.Equal("No asistió a la faena", r.Description));

        vm.Multas.Selected = vm.Multas.Rows[0];
        Assert.True(vm.Multas.CanVoid);
        vm.Multas.VoidReason = "Sí asistió, error en la lista";
        await vm.Multas.VoidCommand.ExecuteAsync(null);
        Assert.Contains(vm.Multas.Rows, r => r.IsVoided && r.StatusLabel == "Anulada");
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
        await Wait(() => vm.Periodos.Cargos.Count == 4);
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
        Assert.Equal("Asignar a las familias nuevas", vm.Periodos.SaveLabel);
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

        // Lo primero es "Cómo se cobra".
        Assert.NotNull(window.GetVisualDescendants().OfType<AjustesView>().FirstOrDefault());
        vm.IsMeses = true;
        Dispatcher.UIThread.RunJobs();
        Assert.NotNull(window.GetVisualDescendants().OfType<PeriodosView>().FirstOrDefault());
        vm.IsMultas = true;
        Dispatcher.UIThread.RunJobs();
        Assert.NotNull(window.GetVisualDescendants().OfType<MultasView>().FirstOrDefault());
        vm.IsHistorial = true;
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

    [AvaloniaFact]
    public async Task How_to_collect_is_answered_with_simple_questions()
    {
        using var db = new TestDb();
        await using (var ctx = db.CreateDbContext())
        {
            ctx.Ajustes.Add(new Sinagua.Core.Comunidad.LocalAjustes
            {
                Id = Admin.CommunityId!.Value, CuotaCents = 15000, MultaCents = 5000,
                Paquetes = [new("p1", "Paquete 1", 1, 15000), new("p2", "Paquete 2", 2, 25000)],
            });
            await ctx.SaveChangesAsync();
        }
        var api = new FakeApi { Offline = true };
        var connectivity = new ConnectivityMonitor(api);
        var sync = new SyncService(db, api, []);
        var connection = new ConnectionStatusViewModel(connectivity, sync, new SyncScheduler(sync, connectivity));
        var vm = new CuotasViewModel(new CuotasDirectory(db), new MovementVoider(db), new PadronDirectory(db, new NoDebts()), Admin, connection, sync,
            new Sinagua.Core.Comunidad.AjustesDirectory(db));
        await vm.RefreshAsync();

        Assert.True(vm.IsAjustes);
        var a = vm.Ajustes;
        Assert.Equal("150", a.FormCuota);
        Assert.Equal(10, a.Days.Count(d => d.IsChecked));

        // Se ve guardado: nada se puede escribir hasta pulsar Editar.
        Assert.False(a.IsEditing);
        Assert.False(a.CanEdit);
        Assert.True(a.ShowEditButton);
        a.EditCommand.Execute(null);
        Assert.True(a.CanEdit);
        a.FormPeriodicidad = Sinagua.Desktop.ViewModels.AjustesViewModel.Periodicidades.Single(p => p.Meses == 2);
        a.NoDaysCommand.Execute(null);
        a.Days[4].IsChecked = true;   // 5
        a.Days[19].IsChecked = true;  // 20
        a.FueraNo = true;
        Assert.Equal("Se cobra cada 2 meses, los días 5 y 20 de cada mes. Fuera de esos días no se cobra. Si no paga a tiempo, multa de $50.00. Se pueden adelantar hasta 3 periodos.", a.Preview);

        await a.ReviewCommand.ExecuteAsync(null);
        Assert.True(a.IsConfirming);
        Assert.Contains(a.Cambios, c => c.What == "Días de pago" && c.Before == "Del 1 al 10" && c.After == "5, 20");
        Assert.Contains(a.Cambios, c => c.What == "Cada cuándo" && c.After == "Cada 2 meses");
        await a.ConfirmSaveCommand.ExecuteAsync(null);
        Assert.StartsWith("Listo: todo quedó guardado.", a.Notice);
        Assert.False(a.IsEditing);
        Assert.False(a.IsConfirming);
        var saved = await new Sinagua.Core.Comunidad.AjustesDirectory(db).GetAsync();
        Assert.Equal([5, 20], saved.DiasPago);
        Assert.False(saved.CobroFueraDeDias);
    }

    [AvaloniaFact]
    public async Task Starting_from_zero_guides_and_saves_packages_and_how_to_collect_together()
    {
        using var db = new TestDb();
        await using (var ctx = db.CreateDbContext())
        {
            ctx.Ajustes.Add(new Sinagua.Core.Comunidad.LocalAjustes { Id = Admin.CommunityId!.Value, DiasPago = [], MesesAdelanto = 0 });
            await ctx.SaveChangesAsync();
        }
        var api = new FakeApi { Offline = true };
        var connectivity = new ConnectivityMonitor(api);
        var sync = new SyncService(db, api, []);
        var connection = new ConnectionStatusViewModel(connectivity, sync, new SyncScheduler(sync, connectivity));
        var vm = new CuotasViewModel(new CuotasDirectory(db), new MovementVoider(db), new PadronDirectory(db, new NoDebts()), Admin, connection, sync,
            new Sinagua.Core.Comunidad.AjustesDirectory(db));
        await vm.RefreshAsync();
        var a = vm.Ajustes;
        Assert.True(a.NeedsSetup);
        Assert.Equal("Se cobra cada mes. Todavía no hay días de pago marcados. Sin multa por atraso. No se paga por adelantado.", a.Preview);
        if (Environment.GetEnvironmentVariable("SINAGUA_SNAPSHOTS") is { } dir)
        {
            foreach (var (mode, suffix) in new[] { (Avalonia.Styling.ThemeVariant.Light, "claro"), (Avalonia.Styling.ThemeVariant.Dark, "oscuro") })
            {
                Avalonia.Application.Current!.RequestedThemeVariant = mode;
                var w = new Avalonia.Controls.Window { Content = new Sinagua.Desktop.Views.AjustesView { DataContext = a }, Width = 1366, Height = 768 };
                w.Show();
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                Avalonia.Headless.AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                Directory.CreateDirectory(dir);
                Avalonia.Headless.HeadlessWindowExtensions.CaptureRenderedFrame(w)?.Save(Path.Combine(dir, $"cuotas-desde-cero-{suffix}.png"));
                w.Close();
            }
            Avalonia.Application.Current!.RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Light;
        }

        Assert.True(a.IsEditing);   // la primera vez se empieza editando
        await a.ReviewCommand.ExecuteAsync(null);
        Assert.True(FormAlertViewModel.Current.IsOpen);
        Assert.Equal(["PayDays", a.Paquetes[0].CuotaField, a.Paquetes[1].CuotaField, a.Paquetes[2].CuotaField],
            FormAlertViewModel.Current.Issues.Select(i => i.Field));
        FormAlertViewModel.Current.CloseCommand.Execute(null);

        a.Days1To10Command.Execute(null);
        a.Paquetes[0].Cuota = "150";
        a.Paquetes[1].Cuota = "250";
        a.Paquetes[2].Activo = false;
        await a.ReviewCommand.ExecuteAsync(null);
        Assert.True(a.IsConfirming);
        await a.ConfirmSaveCommand.ExecuteAsync(null);
        Assert.Null(a.Message);
        Assert.False(a.NeedsSetup);
        var saved = await new Sinagua.Core.Comunidad.AjustesDirectory(db).GetAsync();
        Assert.Equal(10, saved.DiasPago.Count);
        Assert.Equal([15000L, 25000L], saved.Paquetes.Where(p => p.Activo).Select(p => p.CuotaCents!.Value));
    }

    [AvaloniaFact]
    public async Task The_collector_limit_stays_saved_when_packages_change_at_the_same_time()
    {
        using var db = new TestDb();
        await using (var ctx = db.CreateDbContext())
        {
            ctx.Ajustes.Add(new Sinagua.Core.Comunidad.LocalAjustes
            {
                Id = Admin.CommunityId!.Value, MultaCents = 5000, DiasPago = [1, 2, 3, 4, 5, 6, 7, 8, 9, 10], TopeEgresoCents = 50000,
                Paquetes = [new("p1", "Paquete 1", 1, 15000), new("p2", "Paquete 2", 2, 25000)],
            });
            await ctx.SaveChangesAsync();
        }
        var api = new FakeApi { Offline = true };
        var connectivity = new ConnectivityMonitor(api);
        var sync = new SyncService(db, api, []);
        var connection = new ConnectionStatusViewModel(connectivity, sync, new SyncScheduler(sync, connectivity));
        var vm = new CuotasViewModel(new CuotasDirectory(db), new MovementVoider(db), new PadronDirectory(db, new NoDebts()), Admin, connection, sync,
            new Sinagua.Core.Comunidad.AjustesDirectory(db));
        await vm.RefreshAsync();
        var a = vm.Ajustes;
        Assert.Equal("500", a.FormTope);
        Snapshot(a, "como-se-cobra-guardado");

        // Cancelar deja todo como estaba guardado.
        a.EditCommand.Execute(null);
        a.FormTope = "999";
        await a.CancelEditCommand.ExecuteAsync(null);
        Assert.Equal("500", a.FormTope);
        Assert.False(a.IsEditing);

        // Límite y paquete cambiados juntos: se guardan los dos y el límite no se borra.
        a.EditCommand.Execute(null);
        a.FormTope = "800";
        a.Paquetes[1].Cuota = "280";
        await vm.RefreshAsync();   // una sincronización a medias no borra lo que se está escribiendo
        Assert.Equal("800", a.FormTope);
        Snapshot(a, "como-se-cobra-editando");
        await a.ReviewCommand.ExecuteAsync(null);
        Snapshot(a, "como-se-cobra-confirmar");
        Assert.Equal(2, a.Cambios.Count);
        Assert.Contains(a.Cambios, c => c.What == "Límite autorizado para cobradores" && c.Before == "$500.00" && c.After == "$800.00");
        Assert.Contains(a.Cambios, c => c.What == "Paquete 2 · cuota al mes");
        await a.ConfirmSaveCommand.ExecuteAsync(null);

        Assert.Null(a.Message);
        Assert.Equal("800", a.FormTope);
        Assert.Equal("$800.00", a.VerTope);
        Assert.Equal("$280.00", a.Paquetes[1].CuotaLabel);
        Snapshot(a, "como-se-cobra-despues-de-guardar");
        var saved = await new Sinagua.Core.Comunidad.AjustesDirectory(db).GetAsync();
        Assert.Equal(80000, saved.TopeEgresoCents);
        Assert.Equal(28000, saved.Paquetes.Single(p => p.Id == "p2").CuotaCents);

        // Sin cambios no se pide confirmar.
        a.EditCommand.Execute(null);
        await a.ReviewCommand.ExecuteAsync(null);
        Assert.False(a.IsConfirming);
        Assert.False(a.IsEditing);
    }

    /// <summary>Captura en claro y oscuro si se pide con SINAGUA_SNAPSHOTS.</summary>
    private static void Snapshot(Sinagua.Desktop.ViewModels.AjustesViewModel a, string name)
    {
        if (Environment.GetEnvironmentVariable("SINAGUA_SNAPSHOTS") is not { } dir)
        {
            return;
        }
        foreach (var (mode, suffix) in new[] { (Avalonia.Styling.ThemeVariant.Light, "claro"), (Avalonia.Styling.ThemeVariant.Dark, "oscuro") })
        {
            Avalonia.Application.Current!.RequestedThemeVariant = mode;
            var w = new Avalonia.Controls.Window { Content = new Sinagua.Desktop.Views.AjustesView { DataContext = a }, Width = 1366, Height = 900 };
            w.Show();
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            Avalonia.Headless.AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            Directory.CreateDirectory(dir);
            Avalonia.Headless.HeadlessWindowExtensions.CaptureRenderedFrame(w)?.Save(Path.Combine(dir, $"{name}-{suffix}.png"));
            w.Close();
        }
        Avalonia.Application.Current!.RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Light;
    }
}
