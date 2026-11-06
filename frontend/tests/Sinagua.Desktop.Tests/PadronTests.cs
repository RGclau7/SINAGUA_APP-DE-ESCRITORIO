using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.EntityFrameworkCore;
using Sinagua.Core.Auth;
using Sinagua.Core.Connectivity;
using Sinagua.Core.Padron;
using Sinagua.Core.Sync;
using Sinagua.Core.Tests;
using Sinagua.Desktop.ViewModels;
using Sinagua.Desktop.Views;

namespace Sinagua.Desktop.Tests;

public class PadronTests
{
    private static readonly UserSession Admin = new(Guid.NewGuid(), "Ana López", "a@x.mx", Panels.Admin, [Panels.Admin], Guid.NewGuid(), "San Isidro", false);

    public sealed class FixedDebts : IDebtLookup
    {
        public long Owed { get; set; }

        public Task<long> OwedByFamiliaAsync(Guid familiaId, CancellationToken ct = default) => Task.FromResult(Owed);

        public Task<long> OwedByViviendaAsync(Guid viviendaId, CancellationToken ct = default) => Task.FromResult(Owed);
    }

    public static (PadronViewModel Vm, PadronDirectory Padron) Create(TestDb db, IDebtLookup? debts = null)
    {
        var api = new FakeApi { Offline = true };
        var connectivity = new ConnectivityMonitor(api);
        var sync = new SyncService(db, api, []);
        var connection = new ConnectionStatusViewModel(connectivity, sync, new SyncScheduler(sync, connectivity));
        var padron = new PadronDirectory(db, debts ?? new NoDebts());
        return (new PadronViewModel(padron, Admin, connection, sync), padron);
    }

    /// <summary>Unas familias de ejemplo, con dos en el mismo domicilio.</summary>
    public static async Task SeedAsync(PadronDirectory padron)
    {
        var families = new (string Address, string? Neighborhood, string Given, string Paternal, string? Maternal, string? Phone)[]
        {
            ("Calle del Pozo 3", "Centro", "Juana", "Pérez", "Gómez", "4155551201"),
            ("Calle del Pozo 3", "Centro", "Luis", "Ramírez", "Pérez", null),
            ("Callejón Real 9", "Barrio de Abajo", "Margarita", "Hernández", "Soto", "4155551202"),
            ("Camino al Salto 21", "La Loma", "Ramón", "Torres", null, "4155551203"),
            ("Calle Hidalgo 10", "Centro", "Teresa", "Morales", "Cruz", null),
        };
        foreach (var f in families)
        {
            var result = await padron.RegisterFamilyAsync(Admin, new FamilyRegistration(null, f.Address, f.Neighborhood, null, null,
                new HabitanteForm(f.Given, f.Paternal, f.Maternal, f.Phone), ConfirmSharedAddress: true,
                PaqueteId: f.Address == "Calle del Pozo 3" ? "p2" : null));
            Assert.True(result.Success, result.Error);
        }
        var perez = (await padron.ListFamiliasAsync(Admin, "Pérez Gómez")).Rows[0].Familia.Id;
        await padron.CreateHabitanteAsync(Admin, perez, new HabitanteForm("Pedro", "Pérez", "Gómez", null));
        await padron.CreateHabitanteAsync(Admin, perez, new HabitanteForm("Rosa", "Pérez", "Gómez", "4155551299"));
    }

    [AvaloniaFact]
    public async Task Registering_a_family_from_the_side_panel()
    {
        using var db = new TestDb();
        var (vm, _) = Create(db);
        var familias = vm.Familias;
        await vm.RefreshAsync();
        Assert.Equal("Todavía no hay titulares registrados. Pulse el botón + para agregar.", familias.EmptyMessage);

        await familias.NewCommand.ExecuteAsync(null);
        Assert.True(familias.IsFormOpen);
        Assert.Equal("Registrar titular", familias.FormTitle);
        Assert.False(familias.HasPaquete);
        await familias.SaveCommand.ExecuteAsync(null);
        Assert.True(familias.IsFormOpen);
        Assert.Equal("Elija el paquete de la casa.", familias.Message);

        // Primero el paquete: con él aparecen la cuota y un bloque de titular.
        await WaitAsync(() => familias.Paquetes.Count == 3);
        familias.FormPaquete = familias.Paquetes[0];
        Assert.True(familias.HasPaquete);
        Assert.Null(familias.PaqueteInfo); // el paquete ya dice su cuota; no se repite
        var titular = Assert.Single(familias.Titulares);
        titular.GivenNames = "José";
        titular.PaternalSurname = "López";
        titular.MaternalSurname = "Ruiz";
        familias.FormAddress = "Calle Hidalgo 10";
        await familias.SaveCommand.ExecuteAsync(null);

        Assert.False(familias.IsFormOpen);
        Assert.StartsWith("Titular registrado.", familias.Notice);
        var row = Assert.Single(familias.Rows);
        Assert.Equal("López Ruiz", row.Name);
        Assert.Equal("Titular: José López Ruiz", row.HeadLabel);
        Assert.True(row.IsPending);
        Assert.Single(vm.Habitantes.Rows);
        Assert.True(vm.Habitantes.Rows[0].IsHead);
        Assert.Single(vm.Viviendas.Rows);
    }

    [AvaloniaFact]
    public async Task Same_address_shows_a_warning_that_must_be_confirmed()
    {
        using var db = new TestDb();
        var (vm, padron) = Create(db);
        await SeedAsync(padron);
        var familias = vm.Familias;

        await familias.NewCommand.ExecuteAsync(null);
        await WaitAsync(() => familias.Paquetes.Count == 3);
        familias.FormPaquete = familias.Paquetes.Single(p => p.Id == "p1");
        familias.Titulares[0].GivenNames = "Rosa";
        familias.Titulares[0].PaternalSurname = "Martínez";
        familias.FormAddress = "calle hidalgo 10";
        familias.FormNeighborhood = "centro";
        await WaitAsync(() => familias.HasSharedWarning);
        Assert.Equal("En Calle Hidalgo 10, Centro ya hay titular: Morales Cruz. ¿Registrar otro titular en la misma casa?", familias.SharedWarning);

        // La casa tiene el Paquete 1 (una familia): con ese paquete no cabe otra, y se dice antes de pedir confirmar.
        await familias.SaveCommand.ExecuteAsync(null);
        Assert.True(familias.IsFormOpen);
        Assert.Contains("permite hasta 1 familia(s)", familias.Message);

        familias.FormPaquete = familias.Paquetes.Single(p => p.Id == "p2");
        await familias.SaveCommand.ExecuteAsync(null);
        Assert.True(familias.IsFormOpen);
        Assert.Equal("Marque la casilla para confirmar que es otro titular en la misma casa.", familias.Message);

        familias.ConfirmShared = true;
        await familias.SaveCommand.ExecuteAsync(null);
        Assert.False(familias.IsFormOpen);
        var vivienda = vm.Viviendas.Rows.Single(r => r.Address == "Calle Hidalgo 10");
        Assert.Equal(["Martínez", "Morales Cruz"], vivienda.Familias);
        Assert.True(vivienda.IsShared);
    }

    [AvaloniaFact]
    public async Task The_package_decides_how_many_titulares_the_form_asks_for()
    {
        using var db = new TestDb();
        var (vm, _) = Create(db);
        var familias = vm.Familias;
        await familias.NewCommand.ExecuteAsync(null);
        await WaitAsync(() => familias.Paquetes.Count == 3);

        // Paquete 3: tres bloques; el primero obligatorio y los demás opcionales.
        familias.FormPaquete = familias.Paquetes.Single(p => p.Id == "p3");
        Assert.Equal(3, familias.Titulares.Count);
        Assert.Equal("Titular (quien paga el agua)", familias.Titulares[0].Title);
        Assert.Equal("Titular 3 (opcional)", familias.Titulares[2].Title);
        familias.Titulares[0].GivenNames = "Ana";
        familias.Titulares[0].PaternalSurname = "López";
        familias.Titulares[1].GivenNames = "Beto";
        familias.Titulares[1].PaternalSurname = "Ruiz";

        // Con un paquete más chico no se pierde lo escrito: los bloques vacíos se quitan.
        familias.FormPaquete = familias.Paquetes.Single(p => p.Id == "p1");
        Assert.Equal(2, familias.Titulares.Count);
        familias.FormPaquete = familias.Paquetes.Single(p => p.Id == "p2");
        Assert.Equal(2, familias.Titulares.Count);

        familias.FormAddress = "Calle Uno 1";
        await familias.SaveCommand.ExecuteAsync(null);
        Assert.False(familias.IsFormOpen);
        Assert.StartsWith("Se registraron 2 titulares.", familias.Notice);
        var casa = Assert.Single(vm.Viviendas.Rows);
        Assert.Equal(["López", "Ruiz"], casa.Familias);

        // La casa ya registrada está llena con su paquete: no se piden titulares hasta cambiarlo.
        await familias.NewAtViviendaAsync(casa.Vivienda.Id);
        await WaitAsync(() => familias.Casa is not null && familias.FormPaquete is not null);
        Assert.Equal("p2", familias.FormPaquete!.Id);
        Assert.True(familias.IsFull);
        Assert.Contains("Ya vive: López, Ruiz.", familias.PaqueteInfo);
        familias.FormPaquete = familias.Paquetes.Single(p => p.Id == "p3");
        Assert.False(familias.IsFull);
        Assert.Contains("Queda 1 lugar.", familias.PaqueteInfo);
        Assert.Single(familias.Titulares, t => t.IsRequired);
    }

    [AvaloniaFact]
    public async Task Deactivating_a_family_asks_reason_warns_about_debt_and_can_be_undone()
    {
        using var db = new TestDb();
        var debts = new FixedDebts();
        var (vm, padron) = Create(db, debts);
        await SeedAsync(padron);
        var familias = vm.Familias;
        familias.Search = "pérez gómez";
        await familias.RefreshAsync();
        familias.Selected = familias.Rows.Single();
        await WaitAsync(() => familias.Members.Count == 3);
        Assert.True(familias.IsFormOpen);
        Assert.True(familias.ShowRecordActions);

        debts.Owed = 24000;
        familias.StartDeactivateCommand.Execute(null);
        Assert.True(familias.IsDeactivating);
        Assert.False(familias.ShowRecordActions);
        familias.DeactivationReason = "Se mudaron a la ciudad";
        await familias.ConfirmDeactivateCommand.ExecuteAsync(null);
        Assert.Equal("La familia Pérez Gómez tiene un adeudo de $240.00. ¿Darla de baja de todos modos?", familias.DebtWarning);
        Assert.Equal("Dar de baja de todos modos", familias.ConfirmDeactivateLabel);

        await familias.ConfirmDeactivateCommand.ExecuteAsync(null);
        Assert.False(familias.IsFormOpen);
        Assert.Contains("Titular dado de baja.", familias.Notice);
        Assert.Contains("se conserva", familias.Notice);
        Assert.Contains("3 integrante(s)", familias.Notice);
        Assert.Empty(familias.Rows);
        Assert.Equal(4, vm.Habitantes.Rows.Count); // 7 en total menos los 3 de esta familia

        familias.StatusFilter = PadronListViewModel.Statuses.Single(s => s.Value == PadronStatus.Inactive);
        await familias.RefreshAsync();
        familias.Selected = familias.Rows.Single();
        Assert.True(familias.SelectedIsInactive);
        Assert.Contains("Motivo: Se mudaron a la ciudad.", familias.InactiveLabel);
        await familias.ActivateCommand.ExecuteAsync(null);
        Assert.Equal(7, vm.Habitantes.Rows.Count);
    }

    [AvaloniaFact]
    public async Task Adding_a_member_from_the_family_opens_the_habitantes_tab()
    {
        using var db = new TestDb();
        var (vm, padron) = Create(db);
        await SeedAsync(padron);
        await vm.RefreshAsync();
        var torres = vm.Familias.Rows.Single(r => r.Name == "Torres");
        vm.Familias.Selected = torres;

        await vm.Familias.AddMemberCommand.ExecuteAsync(null);

        Assert.Equal(PadronTab.Habitantes, vm.Tab);
        Assert.True(vm.IsHabitantes);
        var habitantes = vm.Habitantes;
        Assert.True(habitantes.IsFormOpen);
        Assert.Equal("Nuevo integrante", habitantes.FormTitle);
        Assert.Equal(torres.Familia.Id, habitantes.FormFamilia?.Id);
        habitantes.FormGivenNames = "Lucía";
        habitantes.FormPaternalSurname = "Torres";
        habitantes.FormPhone = "123";
        await habitantes.SaveCommand.ExecuteAsync(null);
        Assert.Equal("El teléfono debe tener 10 dígitos (o déjelo vacío).", habitantes.Message);
        habitantes.FormPhone = "";
        await habitantes.SaveCommand.ExecuteAsync(null);
        Assert.False(habitantes.IsFormOpen);
        Assert.Equal("2 integrantes", vm.Familias.Rows.Single(r => r.Name == "Torres").MembersLabel);
    }

    [AvaloniaFact]
    public async Task Search_pages_by_twenty()
    {
        using var db = new TestDb();
        var (vm, padron) = Create(db);
        for (var i = 1; i <= 25; i++)
        {
            await padron.CreateViviendaAsync(Admin, $"Calle Juárez {i}", null, null);
        }
        await vm.RefreshAsync();

        Assert.Equal(20, vm.Viviendas.Rows.Count);
        Assert.Equal("Página 1 de 2 · 25 viviendas", vm.Viviendas.PageLabel);
        Assert.True(vm.Viviendas.NextPageCommand.CanExecute(null));
        await vm.Viviendas.NextPageCommand.ExecuteAsync(null);
        Assert.Equal(5, vm.Viviendas.Rows.Count);

        vm.Viviendas.Search = "juarez 1";
        await vm.Viviendas.RefreshAsync();
        Assert.Equal(11, vm.Viviendas.Rows.Count); // 1 y 10 a 19
        vm.Viviendas.Search = "no existe";
        await vm.Viviendas.RefreshAsync();
        Assert.Equal("No hay registros que coincidan con la búsqueda.", vm.Viviendas.EmptyMessage);
    }

    [AvaloniaFact]
    public async Task Screen_renders_tabs_table_and_plus_button()
    {
        using var db = new TestDb();
        var (vm, padron) = Create(db);
        await SeedAsync(padron);
        await vm.RefreshAsync();
        var window = new Window { Content = new PadronView { DataContext = vm }, Width = 1200, Height = 760 };
        window.Show();
        Dispatcher.UIThread.RunJobs();

        Assert.NotNull(window.GetVisualDescendants().OfType<FamiliasView>().FirstOrDefault());
        Assert.Contains(window.GetVisualDescendants().OfType<Button>(), b => b.Classes.Contains("fab") && b.IsVisible);
        Assert.Equal(3, window.GetVisualDescendants().OfType<PadronTabs>().First().GetVisualDescendants().OfType<Avalonia.Controls.Primitives.ToggleButton>().Count());

        vm.IsViviendas = true;
        Dispatcher.UIThread.RunJobs();
        Assert.NotNull(window.GetVisualDescendants().OfType<ViviendasView>().FirstOrDefault());
        Assert.Equal(4, vm.Viviendas.Rows.Count);
    }

    private static async Task WaitAsync(Func<bool> condition)
    {
        for (var i = 0; i < 50 && !condition(); i++)
        {
            await Task.Delay(10);
            Dispatcher.UIThread.RunJobs();
        }
        Assert.True(condition());
    }
}
