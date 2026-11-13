using Avalonia.Headless.XUnit;
using Sinagua.Core.Api;
using Sinagua.Core.Tests;
using Sinagua.Desktop.ViewModels;

namespace Sinagua.Desktop.Tests;

/// <summary>Superadministrador: al darle clic a una comunidad se abre su detalle con sus datos y estadísticas.</summary>
public class CommunityDetailTests
{
    private static readonly Guid Salto = Guid.NewGuid();

    internal static FakeApi Api(Guid? id = null)
    {
        var community = id ?? Salto;
        var api = new FakeApi();
        var admin = new CommunityAdmin(Guid.NewGuid(), "Ana Pérez", "4151112233", "ana@salto.mx");
        api.Communities.Add(new CommunitySummary(community, "El Salto", "Guanajuato", "Dolores Hidalgo", "Camino al pozo s/n", "4150000000",
            "comite@salto.mx", true, "Barrio Alto", 3, admin));
        api.CommunityDetails[community] = new CommunityDetail(community, "El Salto", "Guanajuato", "Dolores Hidalgo", "Camino al pozo s/n",
            "4150000000", "comite@salto.mx", true, "Barrio Alto", new DateTimeOffset(2026, 10, 2, 12, 0, 0, TimeSpan.Zero), null, 3, admin,
            new CommunityPeople(1, 2, 1, 0), 42);
        return api;
    }

    private static async Task<CommunitiesViewModel> Loaded(FakeApi api)
    {
        var vm = new CommunitiesViewModel(api);
        await vm.RefreshAsync();
        return vm;
    }

    [AvaloniaFact]
    public async Task Clicking_a_community_opens_its_detail_and_back_returns_to_the_table()
    {
        var vm = await Loaded(Api());
        Assert.False(vm.IsDetailOpen);

        vm.SelectedRow = vm.Communities.Single();
        await vm.Detail!.LoadAsync();

        Assert.True(vm.IsDetailOpen);
        Assert.Null(vm.SelectedRow); // se limpia para poder volver a darle clic
        var d = vm.Detail;
        Assert.Equal("El Salto", d.Name);
        Assert.Equal("Activa", d.StatusLabel);
        Assert.Equal("Dolores Hidalgo · Barrio Alto", d.Location);
        Assert.Equal("415 000 0000", d.PhoneText);
        Assert.Equal("comite@salto.mx", d.EmailText);
        Assert.Equal("Ana Pérez", d.AdminName);
        Assert.Equal(3, d.UsersCount);
        Assert.Equal(42, d.FamiliasCount);
        Assert.Equal("1 administrador · 2 cobradores · 1 pendiente de activar", d.PeopleText);
        d.BackCommand.Execute(null);
        Assert.False(vm.IsDetailOpen);
    }

    [AvaloniaFact]
    public async Task Without_internet_says_so()
    {
        var api = Api();
        var vm = await Loaded(api);
        vm.OpenDetail(vm.Communities.Single());
        api.Offline = true;
        await vm.Detail!.LoadAsync();

        Assert.Equal("Sin conexión: para ver el detalle de la comunidad se necesita internet.", vm.Detail.Status);
    }
}
