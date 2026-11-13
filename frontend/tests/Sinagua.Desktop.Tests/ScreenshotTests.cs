using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Sinagua.Core.Api;
using Sinagua.Core.Audit;
using Sinagua.Core.Auth;
using Sinagua.Core.Connectivity;
using Sinagua.Core.Sync;
using Sinagua.Core.Tests;
using Sinagua.Core.Users;
using Sinagua.Desktop.ViewModels;
using Sinagua.Desktop.Views;

namespace Sinagua.Desktop.Tests;

/// <summary>
/// Capturas del diseño a 1366x768 en tema claro y oscuro (docs/capturas). Solo guarda
/// imágenes si se define SINAGUA_SNAPSHOTS; además verifica que el tema se aplica.
/// </summary>
public class ScreenshotTests
{
    [AvaloniaTheory]
    [InlineData(ThemeMode.Light, "claro")]
    [InlineData(ThemeMode.Dark, "oscuro")]
    public async Task Login_menu_and_users_in_both_themes(ThemeMode mode, string suffix)
    {
        using var db = new TestDb();
        var api = new FakeApi();
        api.AddUser("lupita@sanisidro.mx", "clave-correcta");
        var connectivity = new ConnectivityMonitor(api);
        var sync = new SyncService(db, api, [new UsersChangeApplier()]);
        var connection = new ConnectionStatusViewModel(connectivity, sync, new SyncScheduler(sync, connectivity));
        var auth = new AuthService(db, api, new InMemoryTokenStore(), connectivity, sync);
        var directory = new UserDirectory(db);
        var theme = new ThemeViewModel(PreferencesStore.InMemory());
        var vm = new MainViewModel(connection, auth, directory, sync, theme, PreferencesStore.InMemory(), api, new AuditQuery(db), new Sinagua.Core.Padron.PadronDirectory(db, new Sinagua.Core.Padron.NoDebts()), new Sinagua.Core.Cuotas.CuotasDirectory(db), new Sinagua.Core.Movements.MovementVoider(db), new Sinagua.Core.Cobranza.CobranzaDirectory(db, new Sinagua.Core.Data.FolioService(db)), new Sinagua.Core.Comunidad.AjustesDirectory(db), new Sinagua.Core.Ingresos.IngresosDirectory(db), GastosTests.Directory(db), new Sinagua.Core.Entregas.EntregasDirectory(db), new Sinagua.Core.Alertas.AlertasDirectory(db), new Sinagua.Core.Reportes.ReportesDirectory(db));
        var window = new MainWindow(auth) { DataContext = vm, Width = 1366, Height = 768 };
        window.Show();

        theme.SetModeCommand.Execute(mode);
        Assert.Equal(mode == ThemeMode.Dark ? Avalonia.Styling.ThemeVariant.Dark : Avalonia.Styling.ThemeVariant.Light,
            Avalonia.Application.Current!.ActualThemeVariant);

        var login = (LoginViewModel)vm.CurrentPage;
        login.Email = "lupita@sanisidro.mx";
        Save(window, $"login-{suffix}");

        login.Password = "clave-correcta";
        await login.LoginCommand.ExecuteAsync(null);
        await connection.SyncNowCommand.ExecuteAsync(null);
        Dispatcher.UIThread.RunJobs();
        var shell = Assert.IsType<ShellViewModel>(vm.CurrentPage);
        var session = shell.Session;

        // Guía de primera vez: mientras no se dice cómo se cobra, solo se abre «Cómo se cobra».
        await Task.Delay(200);
        Dispatcher.UIThread.RunJobs();
        Assert.True(shell.Guide.IsSetup);
        Assert.Equal(ModuleViewModel.CuotasKey, shell.SelectedModule.Title);
        Assert.True(shell.Modules.First(m => m.Title == ModuleViewModel.PadronKey).IsLocked);
        Assert.False(shell.IsBellEnabled);
        Save(window, $"guia-paso1-{suffix}");

        // Al guardar las cuotas de los paquetes se abre el menú y empieza el recorrido con globos.
        var ajustesDir = new Sinagua.Core.Comunidad.AjustesDirectory(db);
        await using (var ctx = db.CreateDbContext())
        {
            // En la app real, los ajustes llegan con la primera sincronización.
            if (!ctx.Ajustes.Any())
            {
                ctx.Ajustes.Add(new Sinagua.Core.Comunidad.LocalAjustes { Id = session.CommunityId!.Value });
                await ctx.SaveChangesAsync();
            }
        }

        var ajustes = await ajustesDir.GetAsync();
        Assert.True((await ajustesDir.UpdatePaquetesAsync(session, [.. ajustes.Paquetes.Select(p => p with { CuotaCents = 15000L * p.Familias })])).Success);
        await shell.Guide.CheckSetupAsync();
        Dispatcher.UIThread.RunJobs();
        Assert.True(shell.Guide.IsTour);
        Assert.False(shell.Modules.First(m => m.Title == ModuleViewModel.PadronKey).IsLocked);
        Assert.False(shell.Guide.CanGoNext);
        await Task.Delay(200);
        Save(window, $"guia-globo-inicio-{suffix}");

        // El globo pide hacer clic en el menú; al hacerlo, ya se puede seguir.
        shell.MenuSelection = shell.MenuModules.First(m => m.Title == ModuleViewModel.HomeKey);
        Assert.True(shell.Guide.CanGoNext);
        shell.Guide.NextCommand.Execute(null);
        Assert.Equal(ModuleViewModel.PadronKey, shell.Guide.Current.Target);
        await Task.Delay(200);
        Save(window, $"guia-globo-registro-{suffix}");
        shell.MenuSelection = shell.MenuModules.First(m => m.Title == ModuleViewModel.PadronKey);
        await Task.Delay(200);
        Save(window, $"guia-globo-registro-listo-{suffix}");
        while (!shell.Guide.IsLast)
        {
            shell.Guide.NextCommand.Execute(null);
            if (!shell.Guide.CanGoNext)
            {
                // Hace clic donde señala el globo (la campanita abre Alertas).
                var target = shell.Guide.Current.Target == GuideViewModel.BellTarget ? ModuleViewModel.AlertasKey : shell.Guide.Current.Target;
                shell.SelectedModule = shell.Modules.First(m => m.Title == target);
            }
        }

        await Task.Delay(200);
        Save(window, $"guia-final-{suffix}");
        shell.Guide.NextCommand.Execute(null);
        Assert.False(shell.Guide.IsTour);
        Save(window, $"menu-{suffix}");

        await directory.CreateAsync(session, new PersonForm("Juan", "Pérez", "Gómez", "4151234567", "Calle del Pozo 1, San Isidro"), "juan@sanisidro.mx", "cobrador", "clave-segura-123");
        await directory.CreateAsync(session, new PersonForm("María", "López", "", "4151234567", "Calle del Pozo 1, San Isidro"), "maria@sanisidro.mx", "administrador", "clave-segura-123");
        var rosa = (await directory.CreateAsync(session, new PersonForm("Rosa", "Hernández", "", "4151234567", "Calle del Pozo 1, San Isidro"), "rosa@sanisidro.mx", "cobrador", "clave-segura-123")).User!;
        await directory.SetActiveAsync(session, rosa.Id, false);
        shell.SelectedModule = shell.Modules.First(m => m.Title == ModuleViewModel.UsersKey);
        var users = Assert.IsType<UsersViewModel>(shell.CurrentContent);
        await users.RefreshAsync();
        Dispatcher.UIThread.RunJobs();
        Save(window, $"usuarios-{suffix}");

        users.Selected = users.Rows.First();
        await Task.Delay(300); // animación del panel
        Save(window, $"usuarios-formulario-{suffix}");
        users.CloseFormCommand.Execute(null);
        await Task.Delay(300);
        users.NewCommand.Execute(null);
        await Task.Delay(300);
        Save(window, $"usuarios-nuevo-{suffix}");
        users.CloseFormCommand.Execute(null);
        await Task.Delay(300);

        // Padrón: familias, alta con domicilio compartido, baja con adeudo, habitantes y viviendas.
        var padronDb = new Sinagua.Core.Padron.PadronDirectory(db, new Sinagua.Core.Padron.NoDebts());
        await PadronTests.SeedAsync(padronDb);
        shell.SelectedModule = shell.Modules.First(m => m.Title == ModuleViewModel.PadronKey);
        var padron = Assert.IsType<PadronViewModel>(shell.CurrentContent);
        await padron.RefreshAsync();
        Dispatcher.UIThread.RunJobs();
        Save(window, $"padron-familias-{suffix}");

        await padron.Familias.NewCommand.ExecuteAsync(null);
        await Task.Delay(300);
        // Guardar con datos faltantes: aviso emergente y, al cerrarlo, campos resaltados.
        padron.Familias.Titular.GivenNames = "Rosa";
        await padron.Familias.SaveCommand.ExecuteAsync(null);
        Save(window, $"aviso-falta-completar-{suffix}");
        FormAlertViewModel.Current.CloseCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Save(window, $"aviso-campos-resaltados-{suffix}");
        padron.Familias.FormPaquete = padron.Familias.Paquetes.FirstOrDefault(p => p.Familias == 2) ?? padron.Familias.Paquetes.FirstOrDefault();
        // Otro titular en la misma casa (cabe 1 más con el Paquete 2) y, el tercero, aviso de ampliar el paquete.
        padron.Familias.Titular.PaternalSurname = "Martínez";
        padron.Familias.FormAddress = "Calle Hidalgo 10";
        padron.Familias.AddTitularCommand.Execute(null);
        padron.Familias.OtrosTitulares[0].GivenNames = "Luis";
        padron.Familias.OtrosTitulares[0].PaternalSurname = "González";
        await Task.Delay(200);
        if (window.GetVisualDescendants().OfType<ScrollViewer>().LastOrDefault(v => v.Extent.Height > v.Viewport.Height) is { } formScroll)
        {
            formScroll.Offset = new Avalonia.Vector(0, 330);
            Dispatcher.UIThread.RunJobs();
        }
        Save(window, $"padron-otro-titular-{suffix}");
        padron.Familias.AddTitularCommand.Execute(null);
        Save(window, $"aviso-paquete-lleno-{suffix}");
        FormAlertViewModel.Current.CloseCommand.Execute(null);
        padron.Familias.OtrosTitulares.Clear();
        padron.Familias.Titular.GivenNames = "Rosa";
        padron.Familias.Titular.PaternalSurname = "Martínez";
        padron.Familias.Titular.MaternalSurname = "Luna";
        padron.Familias.Titular.Phone = "4155550142";
        padron.Familias.FormAddress = "Calle Hidalgo 10";
        padron.Familias.FormNeighborhood = "Centro";
        await Task.Delay(300);
        Save(window, $"padron-registro-{suffix}");
        if (window.GetVisualDescendants().OfType<ScrollViewer>().LastOrDefault(v => v.Extent.Height > v.Viewport.Height) is { } panel)
        {
            panel.Offset = new Avalonia.Vector(0, panel.Extent.Height);
            Dispatcher.UIThread.RunJobs();
            Save(window, $"padron-registro-paquete-{suffix}");
        }
        padron.Familias.CloseFormCommand.Execute(null);
        await Task.Delay(300);

        // Otro titular en una casa ya registrada: viene su paquete y se dice quién vive ahí.
        var hidalgo = (await padronDb.ListViviendasAsync(session, "Hidalgo")).Rows[0].Vivienda.Id;
        await padron.Familias.NewAtViviendaAsync(hidalgo);
        await Task.Delay(300);
        Save(window, $"padron-registro-casa-registrada-{suffix}");
        padron.Familias.CloseFormCommand.Execute(null);
        await Task.Delay(300);

        padron.Familias.Selected = padron.Familias.Rows.First(r => r.Name == "Pérez Gómez");
        await Task.Delay(300);
        Save(window, $"padron-familia-{suffix}");
        // Agregar familia en esa casa: solo los datos del titular (la casa y el paquete ya se conocen).
        await padron.Familias.AddFamilyHereCommand.ExecuteAsync(null);
        FormAlertViewModel.Current.CloseCommand.Execute(null);
        await Task.Delay(300);
        Save(window, $"padron-agregar-familia-{suffix}");
        padron.Familias.CloseFormCommand.Execute(null);
        await Task.Delay(300);
        padron.Familias.Selected = padron.Familias.Rows.First(r => r.Name == "Pérez Gómez");
        await Task.Delay(300);
        padron.Familias.StartDeactivateCommand.Execute(null);
        padron.Familias.DeactivationReason = "Se mudaron a la ciudad";
        padron.Familias.DebtWarning = "La familia Pérez Gómez tiene un adeudo de $240.00. ¿Darla de baja de todos modos?";
        await Task.Delay(100);
        Dispatcher.UIThread.RunJobs();
        window.GetVisualDescendants().OfType<PadronRecordStatus>().First().FindAncestorOfType<ScrollViewer>()?.ScrollToEnd();
        Dispatcher.UIThread.RunJobs();
        Save(window, $"padron-baja-{suffix}");
        padron.Familias.CloseFormCommand.Execute(null);
        await Task.Delay(300);

        padron.IsHabitantes = true;
        await padron.Habitantes.RefreshAsync();
        Dispatcher.UIThread.RunJobs();
        Save(window, $"padron-habitantes-{suffix}");
        padron.IsViviendas = true;
        await padron.Viviendas.RefreshAsync();
        Dispatcher.UIThread.RunJobs();
        Save(window, $"padron-viviendas-{suffix}");
        padron.IsFamilias = true;

        // Cuotas y cargos: meses generados, vista previa, detalle con anulación y cuotas.
        var cuotasDir = new Sinagua.Core.Cuotas.CuotasDirectory(db);
        await CuotasTests.SeedAsync(cuotasDir, session);
        shell.SelectedModule = shell.Modules.First(m => m.Title == ModuleViewModel.CuotasKey);
        var cuotasVm = Assert.IsType<CuotasViewModel>(shell.CurrentContent);
        await cuotasVm.RefreshAsync();
        Dispatcher.UIThread.RunJobs();
        Save(window, $"cuotas-como-se-cobra-{suffix}");
        if (window.GetVisualDescendants().OfType<ScrollViewer>().FirstOrDefault(v => v.Extent.Height > v.Viewport.Height) is { } scroll)
        {
            scroll.Offset = new Avalonia.Vector(0, scroll.Extent.Height);
            Dispatcher.UIThread.RunJobs();
            Save(window, $"cuotas-paquetes-{suffix}");
            scroll.Offset = default;
        }
        cuotasVm.IsMeses = true;
        Dispatcher.UIThread.RunJobs();
        Save(window, $"cuotas-meses-{suffix}");
        await cuotasVm.Periodos.NewCommand.ExecuteAsync(null);
        var nextMonth = DateTime.Today.AddMonths(1);
        cuotasVm.Periodos.FormMonth = CuotasViewModel.MonthOptions[nextMonth.Month - 1];
        cuotasVm.Periodos.FormYear = nextMonth.Year;
        await Task.Delay(300);
        Dispatcher.UIThread.RunJobs();
        Save(window, $"cuotas-generar-{suffix}");
        cuotasVm.Periodos.CloseFormCommand.Execute(null);
        cuotasVm.Periodos.Selected = cuotasVm.Periodos.Rows[0];
        await Task.Delay(300);
        cuotasVm.Periodos.SelectedCargo = cuotasVm.Periodos.Cargos.FirstOrDefault();
        cuotasVm.Periodos.VoidReason = "Familia exenta por acuerdo de asamblea";
        await Task.Delay(100);
        Save(window, $"cuotas-cargos-{suffix}");
        cuotasVm.Periodos.CloseFormCommand.Execute(null);
        cuotasVm.IsMultas = true;
        await cuotasVm.Multas.NewCommand.ExecuteAsync(null);
        cuotasVm.Multas.FormDescription = "No asistió a la faena del 28 de septiembre";
        cuotasVm.Multas.FormAmount = "100";
        cuotasVm.Multas.Familias[0].IsChecked = true;
        cuotasVm.Multas.Familias[2].IsChecked = true;
        await Task.Delay(300);
        Save(window, $"cuotas-multa-{suffix}");
        await cuotasVm.Multas.SaveCommand.ExecuteAsync(null);
        await Task.Delay(300);
        Save(window, $"cuotas-multas-{suffix}");
        cuotasVm.IsHistorial = true;
        await Task.Delay(300);
        Save(window, $"cuotas-lista-{suffix}");

        cuotasVm.IsMeses = true;

        // Cobranza: lista por domicilio, cuadrícula de meses y multas, recibo.
        shell.SelectedModule = shell.Modules.First(m => m.Title == ModuleViewModel.CobranzaKey);
        var cobranza = Assert.IsType<CobranzaViewModel>(shell.CurrentContent);
        var multaTorres = await padronDb.ListFamiliasAsync(session, "torres");
        await cuotasDir.CreateMultasAsync(session, [multaTorres.Rows[0].Familia.Id], "Tirar agua en la calle", "200", DateTime.Today.Year, DateTime.Today.Month);
        await cobranza.RefreshAsync();
        Dispatcher.UIThread.RunJobs();
        Save(window, $"cobranza-{suffix}");
        // Se busca por un integrante (sin acentos ni mayúsculas) y aparece la casa que paga completa.
        cobranza.Cobrar.Search = "RAMIREZ";
        await Task.Delay(400);
        Dispatcher.UIThread.RunJobs();
        Save(window, $"cobranza-busca-integrante-{suffix}");
        cobranza.Cobrar.Search = "";
        await Task.Delay(400);
        cobranza.Cobrar.Selected = cobranza.Cobrar.Rows.First(r => r.Familia == "Torres");
        await Task.Delay(400);
        foreach (var cell in cobranza.Cobrar.Cells.Take(2))
        {
            cell.IsChecked = true;
        }
        await Task.Delay(100);
        Save(window, $"cobranza-cuadricula-{suffix}");
        await cobranza.Cobrar.PayCommand.ExecuteAsync(null);
        await Task.Delay(300);
        Save(window, $"cobranza-recibo-{suffix}");
        cobranza.Cobrar.CloseFormCommand.Execute(null);
        cobranza.IsRecibos = true;
        await Task.Delay(300);
        Save(window, $"cobranza-recibos-{suffix}");
        cobranza.IsCobrar = true;
        await Task.Delay(300);

        // Cobranza con el filtro "Deben" (lo que antes era Deudores) e Inicio.
        cobranza.Cobrar.IsDeben = true;
        await cobranza.Cobrar.RefreshAsync();
        Dispatcher.UIThread.RunJobs();
        Save(window, $"cobranza-deben-{suffix}");
        cobranza.Cobrar.IsTodos = true;
        // Registro: cada familia con su estado de pago (al día, por pagar o debe).
        shell.SelectedModule = shell.Modules.First(m => m.Title == ModuleViewModel.PadronKey);
        padron.IsFamilias = true;
        await padron.RefreshAsync();
        Dispatcher.UIThread.RunJobs();
        Assert.Contains(padron.Familias.Rows, r => r.IsAlDia || r.IsPorPagar || r.IsAtrasada);
        Save(window, $"registro-estado-{suffix}");

        shell.SelectedModule = shell.Modules.First(m => m.Title == ModuleViewModel.HomeKey);
        var home = Assert.IsType<HomeViewModel>(shell.CurrentContent);
        await home.RefreshAsync();
        Dispatcher.UIThread.RunJobs();
        Save(window, $"inicio-{suffix}");

        // Dinero → Entradas: categorías con su saldo y el registro de un ingreso.
        await IngresosTests.SeedAsync(db, session);
        shell.SelectedModule = shell.Modules.First(m => m.Title == ModuleViewModel.DineroKey);
        var dinero = Assert.IsType<DineroViewModel>(shell.CurrentContent);
        var ingresos = dinero.Entradas;
        await ingresos.RefreshAsync();
        Dispatcher.UIThread.RunJobs();
        Save(window, $"ingresos-{suffix}");
        ingresos.NewIngresoCommand.Execute(null);
        ingresos.FormAmount = "150";
        await Task.Delay(300);
        Save(window, $"ingresos-registrar-{suffix}");
        ingresos.CloseFormCommand.Execute(null);

        // Dinero → Salidas: fondos con su saldo y el registro de un gasto.
        await GastosTests.SeedAsync(db, session);
        dinero.IsSalidas = true;
        var gastos = dinero.Salidas;
        await gastos.RefreshAsync();
        Dispatcher.UIThread.RunJobs();
        Save(window, $"gastos-{suffix}");
        gastos.NewGastoCommand.Execute(null);
        gastos.FormConcepto = "Cloro para el tanque";
        gastos.FormAmount = "80";
        await Task.Delay(300);
        Save(window, $"gastos-registrar-{suffix}");
        gastos.CloseFormCommand.Execute(null);

        // Entregas y cortes: lo que cada quien tiene por entregar y recibirlo.
        shell.SelectedModule = shell.Modules.First(m => m.Title == ModuleViewModel.EntregasKey);
        var entregas = Assert.IsType<EntregasViewModel>(shell.CurrentContent);
        await entregas.RefreshAsync();
        Dispatcher.UIThread.RunJobs();
        Save(window, $"entregas-{suffix}");
        entregas.SelectedCorte = entregas.Cortes[0];
        await Task.Delay(300);
        Save(window, $"entregas-corte-{suffix}");
        entregas.CloseFormCommand.Execute(null);

        // Alertas: lo que hay que revisar (aquí, gastos sin comprobante).
        // Se abre con la campanita de arriba (ya no está en el menú).
        Assert.DoesNotContain(shell.MenuModules, m => m.Title == ModuleViewModel.AlertasKey);
        shell.OpenAlertasCommand.Execute(null);
        Assert.Null(shell.MenuSelection);
        var alertas = Assert.IsType<AlertasViewModel>(shell.CurrentContent);
        await alertas.RefreshAsync();
        Dispatcher.UIThread.RunJobs();
        Save(window, $"alertas-{suffix}");

        // Reportes del periodo.
        shell.SelectedModule = shell.Modules.First(m => m.Title == ModuleViewModel.ReportesKey);
        var reportes = Assert.IsType<ReportesViewModel>(shell.CurrentContent);
        await reportes.RefreshAsync();
        Dispatcher.UIThread.RunJobs();
        Save(window, $"reportes-{suffix}");

        // Bitácora (solo lectura, sin botón +) y su detalle.
        await BitacoraTests.SeedAsync(db, 14);
        shell.SelectedModule = shell.Modules.First(m => m.Title == ModuleViewModel.AuditKey);
        var bitacora = Assert.IsType<BitacoraViewModel>(shell.CurrentContent);
        await bitacora.RefreshAsync();
        Dispatcher.UIThread.RunJobs();
        Save(window, $"bitacora-{suffix}");
        bitacora.Selected = bitacora.Rows.First(r => r.IsVoid);
        await Task.Delay(300);
        Save(window, $"bitacora-detalle-{suffix}");
        bitacora.CloseDetailCommand.Execute(null);
        await Task.Delay(300);
        bitacora.Selected = bitacora.Rows.First(r => r.HasChanges);
        await Task.Delay(300);
        Save(window, $"bitacora-cambios-{suffix}");
        bitacora.CloseDetailCommand.Execute(null);
        await Task.Delay(300);

        // Calendario del filtro de fechas abierto, con un rango elegido.
        var picker = window.GetVisualDescendants().OfType<Sinagua.Desktop.Controls.DateRangePicker>().First();
        var trigger = picker.GetVisualDescendants().OfType<Button>().First();
        trigger.Flyout!.ShowAt(trigger);
        Dispatcher.UIThread.RunJobs();
        var today = picker.Model.Today;
        picker.Model.Pick(today.AddDays(-9));
        picker.Model.Pick(today.AddDays(-3));
        Dispatcher.UIThread.RunJobs();
        var popup = Avalonia.Controls.TopLevel.GetTopLevel(picker.CalendarView);
        Save(window, $"calendario-{suffix}", popup);
        trigger.Flyout.Hide();
        shell.SelectedModule = shell.Modules.First(m => m.Title == ModuleViewModel.UsersKey);
        await Task.Delay(300);

        shell.ToggleSidebarCommand.Execute(null);
        await Task.Delay(300); // la animación del ancho
        Save(window, $"menu-compacto-{suffix}");

        // Superadministrador: pantalla de comunidades.
        shell.ToggleSidebarCommand.Execute(null);
        await shell.LogoutCommand.ExecuteAsync(null);
        Dispatcher.UIThread.RunJobs();
        api.AddUser("superadmin@sinagua.test", "clave-correcta", panel: "superadministrador");
        api.Communities.Add(new CommunitySummary(Guid.NewGuid(), "San Isidro", "Guanajuato", "San Miguel de Allende", "San Isidro, camino al pozo s/n", "4151234567", null, true));
        api.Communities.Add(new CommunitySummary(Guid.NewGuid(), "La Cañada", "Guanajuato", "San Miguel de Allende", "La Cañada de la Virgen, km 3", "4157654321", null, true));
        var superLogin = (LoginViewModel)vm.CurrentPage;
        superLogin.Email = "superadmin@sinagua.test";
        superLogin.Password = "clave-correcta";
        await superLogin.LoginCommand.ExecuteAsync(null);
        Dispatcher.UIThread.RunJobs();
        var superShell = Assert.IsType<ShellViewModel>(vm.CurrentPage);
        var communities = Assert.IsType<CommunitiesViewModel>(superShell.CurrentContent);
        await communities.RefreshAsync();
        Dispatcher.UIThread.RunJobs();
        Save(window, $"comunidades-{suffix}");

        // Al darle clic a una comunidad: su detalle y los reportes de la app.
        var detalleApi = CommunityDetailTests.Api(api.Communities[0].Id);
        api.CommunityDetails[api.Communities[0].Id] = detalleApi.CommunityDetails.Values.Single() with { Name = "San Isidro", Zone = null };
        api.CommunityReportes[api.Communities[0].Id] = detalleApi.CommunityReportes.Values.Single();
        foreach (var (k, v) in detalleApi.ReporteMensajes) api.ReporteMensajes[k] = v;
        api.CommunityStats[api.Communities[0].Id] = CommunityStatsTests.Stats();
        communities.SelectedRow = communities.Communities.First(r => r.Name == "San Isidro");
        await communities.Detail!.LoadAsync();
        await Task.Delay(200);
        Save(window, $"comunidad-estadisticas-{suffix}");
        communities.Detail.IsTabReportes = true;
        await Task.Delay(100);
        Save(window, $"comunidad-detalle-{suffix}");
        communities.Detail.Selected = communities.Detail.Reportes[0];
        await Task.Delay(300);
        Save(window, $"comunidad-reporte-{suffix}");
        communities.Detail.BackCommand.Execute(null);

        // Comparar comunidades.
        api.Comparison.Clear();
        api.Comparison.Add(new CommunityComparison(api.Communities[0].Id, "San Isidro", "San Miguel de Allende", true, 42, 36, 86, 640_000, 4_500_000, 250_000, 1_150_000, 3_600_000, 450_000, 2));
        api.Comparison.Add(new CommunityComparison(api.Communities[1].Id, "La Cañada", "San Miguel de Allende", true, 18, 9, 50, 200_000, 1_600_000, 0, 900_000, -50_000, 600_000, 0));
        communities.OpenCompareCommand.Execute(null);
        await communities.Compare!.LoadAsync();
        await Task.Delay(200);
        Save(window, $"comparar-comunidades-{suffix}");
        communities.Compare.BackCommand.Execute(null);

        communities.NewCommand.Execute(null);
        communities.Name = "El Salto";
        communities.Municipality = "San Miguel de Allende";
        communities.Locality = "El Salto, calle del pozo s/n";
        communities.ContactPhone = "4151112233";
        communities.AdminGivenNames = "Felipe";
        communities.AdminPaternalSurname = "Ramírez";
        await Task.Delay(300);
        Save(window, $"comunidades-formulario-{suffix}");

        theme.SetModeCommand.Execute(ThemeMode.Light);
    }

    private static void Save(Window window, string name, Avalonia.Controls.TopLevel? popup = null)
    {
        var dir = Environment.GetEnvironmentVariable("SINAGUA_SNAPSHOTS");
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        if (dir is null)
        {
            return;
        }

        Directory.CreateDirectory(dir);
        window.CaptureRenderedFrame()?.Save(Path.Combine(dir, name + ".png"));
        if (popup is not null && popup != window)
        {
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            popup.CaptureRenderedFrame()?.Save(Path.Combine(dir, name + "-ventana.png"));
        }
    }
}
