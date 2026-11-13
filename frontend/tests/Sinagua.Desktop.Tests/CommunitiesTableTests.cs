using Avalonia.Headless.XUnit;
using Sinagua.Core.Api;
using Sinagua.Core.Tests;
using Sinagua.Desktop.ViewModels;

namespace Sinagua.Desktop.Tests;

/// <summary>Fase 1: tabla de comunidades, buscador, filtros, cambiar administrador con PIN y desactivar.</summary>
public class CommunitiesTableTests
{
    private static readonly Guid Salto = Guid.NewGuid();
    private static readonly Guid Canada = Guid.NewGuid();

    private static FakeApi Api()
    {
        var api = new FakeApi();
        api.Communities.Add(new CommunitySummary(Salto, "El Salto", "Guanajuato", "Dolores Hidalgo", "Camino al pozo", "4150000000", null, true,
            "Barrio Alto", 3, new CommunityAdmin(Guid.NewGuid(), "Ana Pérez", "4151112233", "ana@salto.mx")));
        api.Communities.Add(new CommunitySummary(Canada, "La Cañada", "Guanajuato", "San Miguel de Allende", "Centro", "4150000001", null, false,
            null, 1, null));
        api.CommunityUsers[Salto] = [
            new CommunityUser(Guid.NewGuid(), "Ana Pérez", null, "ana@salto.mx", "administrador", true),
            new CommunityUser(Guid.NewGuid(), "José Núñez", "4159998877", "jose@salto.mx", "cobrador", true),
            new CommunityUser(Guid.NewGuid(), "Baja Total", null, "baja@salto.mx", "cobrador", false),
        ];
        return api;
    }

    private static async Task<CommunitiesViewModel> Loaded(FakeApi api)
    {
        var vm = new CommunitiesViewModel(api);
        await vm.RefreshAsync();
        return vm;
    }

    [AvaloniaFact]
    public async Task Table_shows_location_admin_users_and_status()
    {
        var vm = await Loaded(Api());

        var salto = vm.Communities.Single(r => r.Name == "El Salto");
        Assert.Equal("Dolores Hidalgo · Barrio Alto", salto.Location);
        Assert.Equal("Ana Pérez", salto.AdminName);
        Assert.Equal("415 111 2233", salto.AdminDetail);
        Assert.Equal(3, salto.UsersCount);
        Assert.Equal("Activo", salto.StatusLabel);

        var canada = vm.Communities.Single(r => r.Name == "La Cañada");
        Assert.Equal("San Miguel de Allende · Centro", canada.Location);
        Assert.Equal("Sin administrador", canada.AdminName);
        Assert.Equal("Inactivo", canada.StatusLabel);
    }

    [AvaloniaFact]
    public async Task Search_ignores_accents_and_case_and_filters_by_status()
    {
        var vm = await Loaded(Api());

        vm.Search = "PEREZ";
        Assert.Equal("El Salto", Assert.Single(vm.Communities).Name);
        vm.Search = "miguel";
        Assert.Equal("La Cañada", Assert.Single(vm.Communities).Name);
        vm.Search = "barrio alto";
        Assert.Single(vm.Communities);
        vm.Search = "";

        vm.IsFilterInactive = true;
        Assert.Equal("La Cañada", Assert.Single(vm.Communities).Name);
        vm.IsFilterActive = true;
        Assert.Equal("El Salto", Assert.Single(vm.Communities).Name);
        vm.IsFilterAll = true;
        Assert.Equal(2, vm.Communities.Count);
        Assert.Equal("2 comunidades", vm.ListStatus);
    }

    [AvaloniaFact]
    public async Task Change_admin_asks_to_create_a_pin_first_and_then_for_the_pin()
    {
        var api = Api();
        var vm = await Loaded(api);
        var row = vm.Communities.Single(r => r.Name == "El Salto");

        row.ChangeAdminCommand.Execute(null);
        await Task.Delay(50);
        Assert.True(vm.Dialog.IsOpen);
        Assert.True(vm.Dialog.IsPinMode); // no tiene PIN: primero lo crea
        vm.Dialog.Password = "clave-del-super";
        vm.Dialog.NewPin = "482913";
        vm.Dialog.NewPinConfirmation = "482913";
        await vm.Dialog.SavePinCommand.ExecuteAsync(null);
        Assert.Equal("482913", api.SecurityPin);

        // Sigue con el cambio de administrador: solo personas activas que no son ya administradoras.
        Assert.True(vm.Dialog.IsAdminMode);
        var candidate = Assert.Single(vm.Dialog.Candidates);
        Assert.Equal("José Núñez", candidate.Name);
        vm.Dialog.Candidate = candidate;

        vm.Dialog.AdminPin = "000000";
        await vm.Dialog.SaveAdminCommand.ExecuteAsync(null);
        Assert.Contains("no es correcto", vm.Dialog.Error);
        Assert.Equal("", vm.Dialog.AdminPin);
        Assert.Empty(api.AdminChanges);

        vm.Dialog.AdminPin = "482913";
        vm.Dialog.PreviousCobrador = true;
        await vm.Dialog.SaveAdminCommand.ExecuteAsync(null);
        var (community, request) = Assert.Single(api.AdminChanges);
        Assert.Equal(Salto, community);
        Assert.Equal("cobrador", request.Previous);
        Assert.False(vm.Dialog.IsOpen);
        Assert.Contains("José Núñez ahora es el administrador", vm.Notice);
        Assert.Equal("José Núñez", vm.Communities.Single(r => r.Name == "El Salto").AdminName);
    }

    [AvaloniaFact]
    public async Task Missing_pin_shows_the_popup_and_sends_nothing()
    {
        var api = Api();
        api.SecurityPin = "482913";
        var vm = await Loaded(api);
        await vm.Dialog.OpenChangeAdminAsync(vm.Communities.First());

        await vm.Dialog.SaveAdminCommand.ExecuteAsync(null);

        Assert.True(FormAlertViewModel.Current.IsOpen);
        Assert.Contains(FormAlertViewModel.Current.Issues, i => i.Text.Contains("nuevo administrador"));
        Assert.Contains(FormAlertViewModel.Current.Issues, i => i.Text.Contains("PIN"));
        FormAlertViewModel.Current.CloseCommand.Execute(null);
        Assert.Empty(api.AdminChanges);
    }

    [AvaloniaFact]
    public async Task Deactivate_asks_reason_name_and_pin_and_reactivate_asks_pin()
    {
        var api = Api();
        api.SecurityPin = "482913";
        var vm = await Loaded(api);
        var row = vm.Communities.Single(r => r.Name == "El Salto");

        await vm.Dialog.OpenToggleActiveAsync(row);
        Assert.True(vm.Dialog.IsToggleMode);
        Assert.True(vm.Dialog.IsDeactivating);
        Assert.Equal("¿Desactivar El Salto?", vm.Dialog.Title);

        // Un clic no basta: pide motivo, el nombre escrito y el PIN.
        await vm.Dialog.ConfirmToggleCommand.ExecuteAsync(null);
        Assert.True(FormAlertViewModel.Current.IsOpen);
        Assert.Equal(3, FormAlertViewModel.Current.Issues.Count);
        FormAlertViewModel.Current.CloseCommand.Execute(null);

        vm.Dialog.ToggleMotivo = "El comité pidió pausar el sistema";
        vm.Dialog.ToggleConfirmName = "El Saltito";
        vm.Dialog.TogglePin = "482913";
        await vm.Dialog.ConfirmToggleCommand.ExecuteAsync(null);
        Assert.Contains(FormAlertViewModel.Current.Issues, i => i.Text.Contains("El Salto"));
        FormAlertViewModel.Current.CloseCommand.Execute(null);
        Assert.Empty(api.ActiveChanges);

        vm.Dialog.ToggleConfirmName = "el salto";
        vm.Dialog.TogglePin = "000000";
        await vm.Dialog.ConfirmToggleCommand.ExecuteAsync(null);
        Assert.Contains("no es correcto", vm.Dialog.Error);
        Assert.Equal("", vm.Dialog.TogglePin);

        vm.Dialog.TogglePin = "482913";
        await vm.Dialog.ConfirmToggleCommand.ExecuteAsync(null);
        var change = Assert.Single(api.ActiveChanges);
        Assert.False(change.Active);
        Assert.Equal("El comité pidió pausar el sistema", change.Request.Motivo);
        Assert.Equal("el salto", change.Request.ConfirmName);
        Assert.False(api.Communities.Single(c => c.Id == Salto).IsActive);
        Assert.Contains("quedó desactivada", vm.Notice);
        row = vm.Communities.Single(r => r.Name == "El Salto");
        Assert.Equal("Inactivo", row.StatusLabel);

        // Activar solo pide el PIN.
        await vm.Dialog.OpenToggleActiveAsync(row);
        Assert.Equal("¿Activar El Salto?", vm.Dialog.Title);
        Assert.False(vm.Dialog.IsDeactivating);
        vm.Dialog.TogglePin = "482913";
        await vm.Dialog.ConfirmToggleCommand.ExecuteAsync(null);
        Assert.True(api.Communities.Single(c => c.Id == Salto).IsActive);
    }

    [AvaloniaFact]
    public async Task Change_admin_to_a_new_person_not_in_the_app()
    {
        var api = Api();
        api.SecurityPin = "482913";
        var vm = await Loaded(api);
        await vm.Dialog.OpenChangeAdminAsync(vm.Communities.Single(r => r.Name == "El Salto"));
        Assert.False(vm.Dialog.AdminIsNew); // hay personas para elegir

        vm.Dialog.AdminIsNew = true;
        vm.Dialog.NewAdminName = "Luis Gómez";
        vm.Dialog.NewAdminEmail = "correo-malo";
        vm.Dialog.AdminPin = "482913";
        await vm.Dialog.SaveAdminCommand.ExecuteAsync(null);
        Assert.Contains(FormAlertViewModel.Current.Issues, i => i.Text.Contains("correo"));
        FormAlertViewModel.Current.CloseCommand.Execute(null);
        Assert.Empty(api.AdminChanges);

        vm.Dialog.NewAdminEmail = "LUIS@correo.mx";
        vm.Dialog.NewAdminPhone = "415 222 3344";
        await vm.Dialog.SaveAdminCommand.ExecuteAsync(null);
        var (_, request) = Assert.Single(api.AdminChanges);
        Assert.Null(request.UserId);
        Assert.Equal(new NewAdminRequestData("Luis Gómez", "luis@correo.mx", "4152223344"), request.New);
        Assert.Contains("Le enviamos a luis@correo.mx un PIN", vm.Notice);
    }

    [AvaloniaFact]
    public async Task Change_admin_starts_on_new_person_when_nobody_can_be_chosen()
    {
        var api = Api();
        api.SecurityPin = "482913";
        var vm = await Loaded(api);
        await vm.Dialog.OpenChangeAdminAsync(vm.Communities.Single(r => r.Name == "La Cañada"));
        Assert.True(vm.Dialog.AdminIsNew);
    }
}
