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
        Assert.Equal("Todavía no hay familias registradas. Pulse el botón + para agregar.", familias.EmptyMessage);

        await familias.NewCommand.ExecuteAsync(null);
        Assert.True(familias.IsFormOpen);
        Assert.Equal("Registrar familia", familias.FormTitle);
        Assert.False(familias.HasPaquete);
        await familias.SaveCommand.ExecuteAsync(null);
        Assert.True(familias.IsFormOpen);
        Assert.Equal("Elija el paquete de la casa.", familias.Message);
        // Aviso emergente con todo lo que falta, sin perder lo escrito.
        Assert.True(FormAlertViewModel.Current.IsOpen);
        Assert.Equal("Falta completar", FormAlertViewModel.Current.Title);
        Assert.Equal(["FormPaquete", "GivenNames", "PaternalSurname", "Email", "FormAddress"], FormAlertViewModel.Current.Issues.Select(i => i.Field));
        FormAlertViewModel.Current.CloseCommand.Execute(null);
        Assert.False(FormAlertViewModel.Current.IsOpen);

        await WaitAsync(() => familias.Paquetes.Count == 3);
        familias.FormPaquete = familias.Paquetes[0];
        Assert.True(familias.HasPaquete);
        Assert.Null(familias.PaqueteInfo); // el paquete ya dice su cuota; no se repite
        var titular = familias.Titular;
        titular.GivenNames = "José";
        titular.PaternalSurname = "López";
        titular.MaternalSurname = "Ruiz";
        familias.FormAddress = "Calle Hidalgo 10";

        // Correo mal escrito: se pide uno válido.
        titular.Email = "jose@correo";
        await familias.SaveCommand.ExecuteAsync(null);
        Assert.True(familias.IsFormOpen);
        Assert.Equal("Escriba un correo válido, por ejemplo familia@gmail.com.", familias.Message);
        FormAlertViewModel.Current.CloseCommand.Execute(null);

        titular.Email = "Jose.Lopez@Correo.mx";
        await familias.SaveCommand.ExecuteAsync(null);

        Assert.False(familias.IsFormOpen);
        Assert.StartsWith("Familia registrada. Su PIN para la app llegará a su correo.", familias.Notice);
        var row = Assert.Single(familias.Rows);
        Assert.Equal("López Ruiz", row.Name);
        Assert.Equal("Paquete 1", row.PaqueteLabel);
        Assert.Equal("Titular: José López Ruiz", row.Detail);
        Assert.Equal("Titular: José López Ruiz", row.HeadLabel);
        Assert.True(row.IsPending);
        Assert.False(row.HasNoEmail);

        // Al verla: su correo y que el PIN sale cuando el equipo sincronice.
        familias.Selected = row;
        await WaitAsync(() => familias.HasPinStatus);
        Assert.Equal("jose.lopez@correo.mx", familias.EditEmail);
        Assert.Equal("El PIN se enviará a jose.lopez@correo.mx al sincronizar.", familias.PinStatus);
        familias.CloseFormCommand.Execute(null);
        Assert.Single(vm.Habitantes.Rows);
        Assert.True(vm.Habitantes.Rows[0].IsHead);
        Assert.Single(vm.Viviendas.Rows);
    }

    [AvaloniaFact]
    public async Task Package_limits_the_titulares_and_offers_a_bigger_one()
    {
        using var db = new TestDb();
        var (vm, _) = Create(db);
        await vm.RefreshAsync();
        var familias = vm.Familias;
        await familias.NewCommand.ExecuteAsync(null);
        await WaitAsync(() => familias.Paquetes.Count == 3);
        familias.FormPaquete = familias.Paquetes.Single(p => p.Id == "p2"); // 2 familias
        Assert.Equal("1 de 2 familias", familias.Cupo);
        familias.Titular.GivenNames = "Ana";
        familias.Titular.PaternalSurname = "Álvarez";
        familias.Titular.Email = "ana@correo.mx";
        familias.FormAddress = "Calle del Pozo 3";

        familias.AddTitularCommand.Execute(null);
        Assert.Single(familias.OtrosTitulares);
        Assert.Equal("Titular 2", familias.OtrosTitulares[0].Title);
        Assert.Equal("2 de 2 familias", familias.Cupo);
        Assert.False(familias.CabeOtro);
        familias.OtrosTitulares[0].GivenNames = "Rosa";
        familias.OtrosTitulares[0].PaternalSurname = "Peña";
        familias.OtrosTitulares[0].Email = "rosa@correo.mx";

        // El tercero no cabe: aviso con la opción de ampliar el paquete, sin perder lo escrito.
        familias.AddTitularCommand.Execute(null);
        Assert.True(FormAlertViewModel.Current.IsOpen);
        Assert.Equal("Ya no caben más familias", FormAlertViewModel.Current.Title);
        Assert.StartsWith("El Paquete 2 solo permite 2 familias", FormAlertViewModel.Current.Issues[0].Text);
        Assert.Equal("Cambiar al Paquete 3", FormAlertViewModel.Current.ActionText);
        Assert.Single(familias.OtrosTitulares);
        FormAlertViewModel.Current.RunActionCommand.Execute(null);
        Assert.Equal("p3", familias.FormPaquete!.Id);
        Assert.Equal(2, familias.OtrosTitulares.Count);
        Assert.Equal("Rosa", familias.OtrosTitulares[0].GivenNames);
        Assert.Equal("3 de 3 familias", familias.Cupo);

        // Falta el nombre del tercero (y el correo de su familia): aviso que lo señala.
        await familias.SaveCommand.ExecuteAsync(null);
        Assert.Equal("Titular 3: escriba el nombre o nombres.", FormAlertViewModel.Current.Issues[0].Text);
        Assert.Contains(FormAlertViewModel.Current.Issues, i => i.Text == "Titular 3: escriba el correo de su familia.");
        FormAlertViewModel.Current.CloseCommand.Execute(null);
        familias.OtrosTitulares[1].GivenNames = "Luis";
        familias.OtrosTitulares[1].PaternalSurname = "González";
        familias.OtrosTitulares[1].Email = "luis@correo.mx";
        await familias.SaveCommand.ExecuteAsync(null);

        Assert.False(familias.IsFormOpen);
        Assert.Equal(3, familias.Rows.Count);
        Assert.All(familias.Rows, r => Assert.False(r.HasNoEmail));
        Assert.Single(vm.Viviendas.Rows);
    }

    [AvaloniaFact]
    public async Task Viewing_a_family_shows_the_house_room_and_warns_when_full()
    {
        using var db = new TestDb();
        var (vm, padron) = Create(db);
        Assert.True((await padron.RegisterFamilyAsync(Admin, new FamilyRegistration(null, "Privada de San Miguelito", null, null, null,
            new HabitanteForm("Martín", "Ramírez", "Méndez", null), PaqueteId: "p2", OtrosTitulares: [new HabitanteForm("Rosa", "Peña", null, null)]))).Success);
        await vm.RefreshAsync();
        var familias = vm.Familias;
        familias.Selected = familias.Rows.First(r => r.Name == "Ramírez Méndez");
        await WaitAsync(() => familias.EditCupo.Length > 0);
        Assert.Equal("2 de 2 familias en la casa · Paquete 2", familias.EditCupo);
        Assert.False(familias.EditCabeOtra);

        await familias.AddFamilyHereCommand.ExecuteAsync(null);
        Assert.True(familias.IsNew);
        Assert.True(familias.IsAddingToHouse);
        Assert.Equal("Agregar familia", familias.FormTitle);
        Assert.Equal("Privada de San Miguelito", familias.CasaLabel);
        Assert.Equal("Cupo: 2 de 2 familias · Paquete 2", familias.CasaCupo);
        Assert.True(FormAlertViewModel.Current.IsOpen);
        Assert.Equal("Ya no caben más familias", FormAlertViewModel.Current.Title);
        Assert.Equal("Cambiar al Paquete 3", FormAlertViewModel.Current.ActionText);
        FormAlertViewModel.Current.CloseCommand.Execute(null);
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
        familias.Titular.GivenNames = "Rosa";
        familias.Titular.PaternalSurname = "Martínez";
        familias.Titular.Email = "rosa@correo.mx";
        familias.FormAddress = "calle hidalgo 10";
        familias.FormNeighborhood = "centro";
        await WaitAsync(() => familias.HasSharedWarning);
        Assert.Equal("En Calle Hidalgo 10, Centro ya vive: Morales Cruz. ¿Registrar otra familia en la misma casa?", familias.SharedWarning);

        // La casa tiene el Paquete 1 (una familia): con ese paquete no cabe otra, y se dice antes de pedir confirmar.
        await familias.SaveCommand.ExecuteAsync(null);
        Assert.True(familias.IsFormOpen);
        Assert.Contains("permite hasta 1 familia(s)", familias.Message);

        familias.FormPaquete = familias.Paquetes.Single(p => p.Id == "p2");
        await familias.SaveCommand.ExecuteAsync(null);
        Assert.True(familias.IsFormOpen);
        Assert.Equal("Marque la casilla para confirmar que es otra familia en la misma casa.", familias.Message);

        familias.ConfirmShared = true;
        await familias.SaveCommand.ExecuteAsync(null);
        Assert.False(familias.IsFormOpen);
        var vivienda = vm.Viviendas.Rows.Single(r => r.Address == "Calle Hidalgo 10");
        Assert.Equal(["Martínez", "Morales Cruz"], vivienda.Familias);
        Assert.True(vivienda.IsShared);
    }

    [AvaloniaFact]
    public async Task A_second_family_in_a_registered_house_needs_a_package_with_room()
    {
        using var db = new TestDb();
        var (vm, _) = Create(db);
        var familias = vm.Familias;
        await familias.NewCommand.ExecuteAsync(null);
        await WaitAsync(() => familias.Paquetes.Count == 3);
        familias.Titular.GivenNames = "Ana";
        familias.Titular.PaternalSurname = "López";
        familias.Titular.Email = "ana@correo.mx";
        familias.FormPaquete = familias.Paquetes.Single(p => p.Id == "p1");
        familias.FormAddress = "Calle Uno 1";
        await familias.SaveCommand.ExecuteAsync(null);
        var casa = Assert.Single(vm.Viviendas.Rows);

        // Casa ya registrada: viene su paquete y se dice quién vive ahí.
        await familias.NewAtViviendaAsync(casa.Vivienda.Id);
        await WaitAsync(() => familias.Casa is not null && familias.FormPaquete is not null);
        Assert.Equal("p1", familias.FormPaquete!.Id);
        Assert.True(familias.IsFull);
        Assert.Contains("Aquí ya vive: López.", familias.PaqueteInfo);
        familias.Titular.GivenNames = "Beto";
        familias.Titular.PaternalSurname = "Ruiz";
        familias.Titular.Email = "beto@correo.mx";
        await familias.SaveCommand.ExecuteAsync(null);
        Assert.Contains("no alcanza", familias.Message);
        Assert.Equal("Ya no caben más familias", FormAlertViewModel.Current.Title);
        Assert.Equal("Cambiar al Paquete 2", FormAlertViewModel.Current.ActionText);
        FormAlertViewModel.Current.CloseCommand.Execute(null);

        familias.FormPaquete = familias.Paquetes.Single(p => p.Id == "p2");
        Assert.False(familias.IsFull);
        Assert.Contains("Cabe 1 familia más.", familias.PaqueteInfo);
        await familias.SaveCommand.ExecuteAsync(null);
        Assert.False(familias.IsFormOpen);
        Assert.Equal(["López", "Ruiz"], vm.Viviendas.Rows.Single().Familias);
        Assert.All(familias.Rows, r => Assert.Equal("Paquete 2", r.PaqueteLabel));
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
        Assert.Contains("Familia dada de baja.", familias.Notice);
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
    public async Task Titular_data_is_fixed_from_the_family_and_the_house_lists_its_families()
    {
        using var db = new TestDb();
        var (vm, padron) = Create(db);
        await SeedAsync(padron);
        await vm.RefreshAsync();
        var familias = vm.Familias;
        familias.Selected = familias.Rows.Single(r => r.Name == "Torres");
        await WaitAsync(() => familias.HasEditHead && familias.CasaFamilias.Count > 0);
        Assert.Equal("Ramón", familias.EditTitular.GivenNames);
        Assert.Equal("Titular: Ramón Torres", familias.Selected!.Detail);
        Assert.Equal(["Torres · titular Ramón Torres"], familias.CasaFamilias);

        familias.EditTitular.GivenNames = "";
        await familias.SaveCommand.ExecuteAsync(null);
        Assert.Equal("Escriba el nombre o nombres del titular.", FormAlertViewModel.Current.Issues[0].Text);
        FormAlertViewModel.Current.CloseCommand.Execute(null);

        familias.EditTitular.GivenNames = "Ramón Antonio";
        await familias.SaveCommand.ExecuteAsync(null);
        Assert.False(familias.IsFormOpen);
        Assert.Equal("Titular: Ramón Antonio Torres", familias.Rows.Single(r => r.Name == "Torres").HeadLabel);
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
