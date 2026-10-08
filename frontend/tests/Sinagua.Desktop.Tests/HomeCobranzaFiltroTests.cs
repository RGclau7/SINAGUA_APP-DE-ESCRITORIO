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

public class HomeCobranzaFiltroTests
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
        Assert.Equal([(ModuleViewModel.CobranzaKey, "todos"), (ModuleViewModel.CobranzaKey, "deben"), (ModuleViewModel.PadronKey, "nuevo")], navigated);
    }

    [AvaloniaFact]
    public async Task Cobranza_filter_shows_who_owes_most_first()
    {
        using var db = new TestDb();
        await CobranzaTests.SeedAsync(db, Admin);
        var cobrar = CobranzaTests.Create(db, Admin).Vm.Cobrar;

        cobrar.IsDeben = true;
        await cobrar.RefreshAsync();
        Assert.Equal(5, cobrar.Rows.Count);
        var first = cobrar.Rows[0];
        Assert.Equal("Ramón Torres", first.Titular);
        Assert.StartsWith("2 periodos y 1 multa · desde ", first.Detalle);
        Assert.Equal("5 de 5 deben · $1,600.00 por cobrar", cobrar.Resumen);

        cobrar.IsAlCorriente = true;
        await cobrar.RefreshAsync();
        Assert.Empty(cobrar.Rows);
        Assert.Equal("Ningún titular está al corriente todavía.", cobrar.EmptyMessage);

        // Desmarcar el filtro activo no lo apaga: siempre hay uno elegido.
        cobrar.IsAlCorriente = false;
        Assert.True(cobrar.IsAlCorriente);

        cobrar.IsTodos = true;
        cobrar.Search = "RAMON torres";
        await cobrar.RefreshAsync();
        Assert.Single(cobrar.Rows);
    }
}
