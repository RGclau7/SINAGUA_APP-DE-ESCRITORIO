using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Sinagua.Core.Auth;
using Sinagua.Core.Cobranza;
using Sinagua.Core.Comunidad;
using Sinagua.Core.Data;
using Sinagua.Core.Sync;
using Sinagua.Core.Tests;
using Sinagua.Desktop.ViewModels;

namespace Sinagua.Desktop.Tests;

public class HomeDeudoresTests
{
    private static readonly UserSession Admin = new(Guid.NewGuid(), "Ana López", "a@x.mx", Panels.Admin, [Panels.Admin], Guid.NewGuid(), "San Isidro", false);

    [AvaloniaFact]
    public async Task Home_shows_pay_day_numbers_and_big_buttons()
    {
        using var db = new TestDb();
        await CobranzaTests.SeedAsync(db, Admin);
        await using (var ctx = db.CreateDbContext())
        {
            ctx.Ajustes.Add(new LocalAjustes { Id = Admin.CommunityId!.Value, CuotaCents = 15000, DiasPago = [.. Enumerable.Range(1, 31)] });
            await ctx.SaveChangesAsync();
        }
        var navigated = new List<(string, string?)>();
        var home = new HomeViewModel(new CobranzaDirectory(db, new FolioService(db)), new AjustesDirectory(db), Admin,
            new SyncService(db, new FakeApi { Offline = true }, []), (k, a) => navigated.Add((k, a)));
        await home.RefreshAsync();

        Assert.Equal("Hola, Ana", home.Greeting);
        Assert.True(home.IsPayDay);
        Assert.Equal("Hoy es día de cobro.", home.PayDayText);
        Assert.Equal("5", home.Titulares);
        Assert.Equal("5", home.Deudores);

        home.CobrarCommand.Execute(null);
        home.VerDeudoresCommand.Execute(null);
        home.RegistrarTitularCommand.Execute(null);
        Assert.Equal([(ModuleViewModel.CobranzaKey, null), (ModuleViewModel.DeudoresKey, null), (ModuleViewModel.PadronKey, "nuevo")], navigated);
    }

    [AvaloniaFact]
    public async Task Deudores_lists_who_owes_most_first_and_opens_cobro()
    {
        using var db = new TestDb();
        await CobranzaTests.SeedAsync(db, Admin);
        var opened = new List<Guid>();
        var vm = new DeudoresViewModel(new CobranzaDirectory(db, new FolioService(db)), Admin, new SyncService(db, new FakeApi { Offline = true }, []), opened.Add);
        await vm.RefreshAsync();

        Assert.Equal(5, vm.Rows.Count);
        var first = vm.Rows[0];
        Assert.Equal("Ramón Torres", first.Titular);
        Assert.Equal("2 periodos y 1 multa", first.Detalle);
        Assert.StartsWith("Debe desde ", first.Desde);
        Assert.Equal("5 de 5 titulares deben · $1,600.00 por cobrar", vm.Resumen);

        vm.CobrarCommand.Execute(first);
        Assert.Equal([first.Row.FamiliaId], opened);

        vm.Search = "nadie";
        await vm.RefreshAsync();
        Assert.Equal("No hay deudores que coincidan con la búsqueda.", vm.EmptyMessage);
    }
}
