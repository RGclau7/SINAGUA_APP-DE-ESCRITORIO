using Avalonia.Headless.XUnit;
using Sinagua.Core.Auth;
using Sinagua.Core.Connectivity;
using Sinagua.Core.Ingresos;
using Sinagua.Core.Movements;
using Sinagua.Core.Sync;
using Sinagua.Core.Tests;
using Sinagua.Desktop.ViewModels;

namespace Sinagua.Desktop.Tests;

public class IngresosTests
{
    private static readonly UserSession Admin = new(Guid.NewGuid(), "Ana López", "a@x.mx", Panels.Admin, [Panels.Admin], Guid.NewGuid(), "San Isidro", false);

    internal static IngresosViewModel Create(TestDb db)
    {
        var api = new FakeApi { Offline = true };
        var connectivity = new ConnectivityMonitor(api);
        var sync = new SyncService(db, api, []);
        var connection = new ConnectionStatusViewModel(connectivity, sync, new SyncScheduler(sync, connectivity));
        return new IngresosViewModel(new IngresosDirectory(db), new MovementVoider(db), Admin, connection, sync);
    }

    public static async Task SeedAsync(TestDb db, UserSession session)
    {
        var ingresos = new IngresosDirectory(db);
        var banos = (await ingresos.CreateCategoriaAsync(session, "Baños comunitarios", "Lo que se cobra por usar los baños")).Id;
        var salon = (await ingresos.CreateCategoriaAsync(session, "Renta del salón", null)).Id;
        await ingresos.RegisterAsync(session, banos, "185", ingresos.Today.AddDays(-7), "Domingo de tianguis");
        await ingresos.RegisterAsync(session, banos, "120", ingresos.Today, null);
        await ingresos.RegisterAsync(session, salon, "800", ingresos.Today.AddDays(-2), "Boda de la familia Torres");
    }

    [AvaloniaFact]
    public async Task First_time_asks_for_a_category_then_registers_and_voids()
    {
        using var db = new TestDb();
        var vm = Create(db);
        await vm.RefreshAsync();

        Assert.True(vm.HasNoCategorias);
        Assert.Equal("Primero cree una categoría, por ejemplo «Baños comunitarios».", vm.EmptyMessage);

        // El "+" sin categorías lleva a crear la primera.
        vm.NewIngresoCommand.Execute(null);
        Assert.True(vm.IsCategoria);
        vm.FormName = "Baños comunitarios";
        await vm.SaveCommand.ExecuteAsync(null);
        Assert.False(vm.IsFormOpen);
        Assert.Equal("Baños comunitarios", vm.SelectedCategoria!.Name);

        vm.NewIngresoCommand.Execute(null);
        Assert.True(vm.IsNuevoIngreso);
        Assert.Equal("Baños comunitarios", vm.FormCategoria!.Label);
        vm.FormAmount = "250";
        vm.FormNote = "Domingo";
        await vm.SaveCommand.ExecuteAsync(null);
        Assert.StartsWith("Se registró un ingreso de $250.00 en Baños comunitarios.", vm.Notice);
        Assert.Equal("$250.00", vm.Categorias[1].Saldo);

        vm.Selected = vm.Rows[0];
        Assert.True(vm.CanVoid);
        vm.VoidReason = "Se registró dos veces";
        await vm.VoidCommand.ExecuteAsync(null);
        Assert.Equal("$0.00", vm.Categorias[1].Saldo);
        Assert.True(vm.Rows[0].IsVoided);
    }

    [AvaloniaFact]
    public async Task Cards_filter_by_category_and_edit_one()
    {
        using var db = new TestDb();
        await SeedAsync(db, Admin);
        var vm = Create(db);
        await vm.RefreshAsync();

        Assert.Equal(["Todas las categorías", "Baños comunitarios", "Renta del salón"], vm.Categorias.Select(c => c.Name));
        Assert.Equal("$1,105.00", vm.Categorias[0].Saldo);
        Assert.Equal(3, vm.Rows.Count);

        vm.SelectedCategoria = vm.Categorias[2];
        await vm.RefreshAsync();
        Assert.Single(vm.Rows);
        Assert.Equal("", vm.Resumen);
        vm.Search = "boda";
        await vm.RefreshAsync();
        Assert.Equal("Suma de lo encontrado: $800.00", vm.Resumen);

        vm.EditCategoriaCommand.Execute(vm.Categorias[2]);
        Assert.Equal("En este fondo hay $800.00 (1 ingreso).", vm.EditingSaldo);
        vm.FormActive = false;
        await vm.SaveCommand.ExecuteAsync(null);
        Assert.True(vm.Categorias.Single(c => c.Name == "Renta del salón").IsInactive);
        Assert.Equal(["Baños comunitarios"], vm.ActiveCategorias.Select(c => c.Label));
    }
}

public class DineroComboTests
{
    private static readonly UserSession Admin = new(Guid.NewGuid(), "Ana López", "a@x.mx", Panels.Admin, [Panels.Admin], Guid.NewGuid(), "San Isidro", false);

    [AvaloniaFact]
    public async Task The_dropdown_shows_the_chosen_category()
    {
        using var db = new TestDb();
        await IngresosTests.SeedAsync(db, Admin);
        var vm = IngresosTests.Create(db);
        await vm.RefreshAsync();
        var window = new Avalonia.Controls.Window { Content = new Sinagua.Desktop.Views.IngresosView { DataContext = vm }, Width = 1300, Height = 760 };
        window.Show();
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        var combo = Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(window).OfType<Avalonia.Controls.ComboBox>().First();

        combo.SelectedIndex = 2;
        for (var i = 0; i < 50; i++) { await Task.Delay(20); Avalonia.Threading.Dispatcher.UIThread.RunJobs(); }

        Assert.Equal("Renta del salón", vm.SelectedCategoria?.Name);
        Assert.Equal("Renta del salón", (combo.SelectedItem as CategoriaCardViewModel)?.Name);
        Assert.Single(vm.Rows);
        Avalonia.Headless.AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        // El recuadro de la lista muestra la categoría elegida (antes se quedaba en blanco).
        var texts = Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(combo).OfType<Avalonia.Controls.TextBlock>().Select(t => t.Text).ToList();
        Assert.Contains("Renta del salón", texts);
    }
}
