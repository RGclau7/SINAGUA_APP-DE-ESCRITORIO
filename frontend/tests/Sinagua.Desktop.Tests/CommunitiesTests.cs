using Avalonia.Headless.XUnit;
using Sinagua.Core.Api;
using Sinagua.Core.Tests;
using Sinagua.Desktop.ViewModels;

namespace Sinagua.Desktop.Tests;

/// <summary>Alta de comunidades por el superadministrador (requiere conexión).</summary>
public class CommunitiesTests
{
    private static CommunitiesViewModel Filled(FakeApi api)
    {
        var vm = new CommunitiesViewModel(api)
        {
            Name = "El Salto",
            State = "Guanajuato",
            Municipality = "San Miguel de Allende",
            Locality = "El Salto, camino al pozo s/n",
            ContactPhone = "415 123 4567",
            AdminGivenNames = "Felipe",
            AdminPaternalSurname = "Ramírez",
            AdminPhone = "(415) 222-3344",
            AdminAddress = "Calle Hidalgo 5, El Salto",
            AdminEmail = "Felipe@ElSalto.mx",
            AdminPassword = "una-clave-segura",
        };
        return vm;
    }

    [AvaloniaFact]
    public async Task Superadmin_registers_community_with_its_first_admin()
    {
        var api = new FakeApi();
        var vm = new CommunitiesViewModel(api);
        Assert.False(vm.IsFormOpen);
        vm.NewCommand.Execute(null); // botón "+"
        Assert.True(vm.IsFormOpen);
        vm = Filled(api);
        vm.IsFormOpen = true;

        await vm.CreateCommand.ExecuteAsync(null);

        var sent = Assert.Single(api.CreatedCommunities);
        Assert.Equal("4151234567", sent.ContactPhone);
        Assert.Equal("4152223344", sent.Admin.Phone);
        Assert.Equal("felipe@elsalto.mx", sent.Admin.Email);
        Assert.Null(sent.Admin.MaternalSurname);
        Assert.Contains("registrada", vm.Notice);
        Assert.False(vm.IsFormOpen); // vuelve a la tabla actualizada
        Assert.Single(vm.Communities);
        Assert.Equal("", vm.Name);
    }

    [AvaloniaTheory]
    [InlineData("Name", "", "El nombre de la comunidad es obligatorio.")]
    [InlineData("Municipality", "", "El municipio es obligatorio.")]
    [InlineData("ContactPhone", "123", "El teléfono de contacto debe tener 10 dígitos.")]
    [InlineData("AdminPaternalSurname", "", "Administrador: El apellido paterno es obligatorio.")]
    [InlineData("AdminAddress", "", "Administrador: La dirección es obligatoria.")]
    [InlineData("AdminPhone", "", "Administrador: El teléfono es obligatorio.")]
    [InlineData("AdminPassword", "corta", "Administrador: la contraseña debe tener al menos 10 caracteres.")]
    public async Task Missing_data_is_reported_before_sending(string property, string value, string error)
    {
        var api = new FakeApi();
        var vm = Filled(api);
        typeof(CommunitiesViewModel).GetProperty(property)!.SetValue(vm, value);

        await vm.CreateCommand.ExecuteAsync(null);

        Assert.True(vm.MessageIsError);
        Assert.Equal(error, vm.Message);
        Assert.Empty(api.CreatedCommunities);
    }

    [AvaloniaFact]
    public async Task Server_errors_are_shown_per_field()
    {
        var api = new FakeApi();
        api.Communities.Add(new CommunitySummary(Guid.NewGuid(), "El Salto", "Guanajuato", "SMA", "x", "4150000000", null, true));
        var vm = Filled(api);

        await vm.CreateCommand.ExecuteAsync(null);

        Assert.True(vm.MessageIsError);
        Assert.Equal("Ya existe una comunidad con ese nombre.", vm.Message);
    }

    [AvaloniaFact]
    public async Task Without_connection_it_explains_that_internet_is_needed()
    {
        var api = new FakeApi { Offline = true };
        var vm = Filled(api);
        await vm.RefreshAsync();

        await vm.CreateCommand.ExecuteAsync(null);

        Assert.Contains("requiere internet", vm.ListStatus);
        Assert.Contains("se necesita internet", vm.Message);
    }
}
