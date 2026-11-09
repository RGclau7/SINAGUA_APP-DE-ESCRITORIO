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
    public async Task Deactivate_and_reactivate_with_confirmation()
    {
        var api = Api();
        var vm = await Loaded(api);
        var row = vm.Communities.Single(r => r.Name == "El Salto");

        row.ToggleActiveCommand.Execute(null);
        Assert.True(vm.Dialog.IsToggleMode);
        Assert.Equal("¿Desactivar El Salto?", vm.Dialog.Title);
        await vm.Dialog.ConfirmToggleCommand.ExecuteAsync(null);

        Assert.False(api.Communities.Single(c => c.Id == Salto).IsActive);
        Assert.Contains("quedó desactivada", vm.Notice);
        row = vm.Communities.Single(r => r.Name == "El Salto");
        Assert.Equal("Inactivo", row.StatusLabel);

        row.ToggleActiveCommand.Execute(null);
        Assert.Equal("¿Activar El Salto?", vm.Dialog.Title);
        await vm.Dialog.ConfirmToggleCommand.ExecuteAsync(null);
        Assert.True(api.Communities.Single(c => c.Id == Salto).IsActive);
    }
}
