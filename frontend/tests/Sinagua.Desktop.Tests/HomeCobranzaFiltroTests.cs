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
    public async Task Home_shows_welcome_month_calendar_and_pay_days()
    {
        using var db = new TestDb();
        await CobranzaTests.SeedAsync(db, Admin);
        await using (var ctx = db.CreateDbContext())
        {
            ctx.Ajustes.Add(new LocalAjustes { Id = Admin.CommunityId!.Value, CuotaCents = 15000, DiasPago = [1, 2, 3, 4, 5, 6, 7, 8, 9, 10] });
            await ctx.SaveChangesAsync();
        }
        var home = new HomeViewModel(new AjustesDirectory(db), null, Admin,
            new SyncService(db, new FakeApi { Offline = true }, []), () => new DateTime(2026, 10, 22));
        await home.RefreshAsync();

        Assert.Equal("Bienvenido, Ana", home.Greeting);
        Assert.Equal("Octubre 2026", home.MonthTitle);
        Assert.False(home.IsPayDay);
        // Octubre 2026 empieza en jueves: 3 casillas vacías (L, M, M) y 31 días.
        Assert.Equal(3 + 31, home.Days.Count);
        Assert.Equal(3, home.Days.Count(d => d.Text == ""));
        Assert.Equal(10, home.Days.Count(d => d.IsPayDay));
        Assert.Equal("22", Assert.Single(home.Days, d => d.IsToday).Text);
        Assert.False(home.CanSeeMoney);
    }

    [AvaloniaFact]
    public async Task Cobranza_filter_shows_who_owes_most_first()
    {
        using var db = new TestDb();
        await CobranzaTests.SeedAsync(db, Admin);
        var cobrar = CobranzaTests.Create(db, Admin).Vm.Cobrar;

        cobrar.IsDeben = true;
        await cobrar.RefreshAsync();
        Assert.Equal(4, cobrar.Rows.Count); // la casa compartida paga una sola cuota
        var first = cobrar.Rows[0];
        Assert.Equal("Ramón Torres", first.Titular);
        Assert.StartsWith("2 periodos y 1 multa · desde ", first.Detalle);
        Assert.Equal("4 de 5 deben · $1,300.00 por cobrar", cobrar.Resumen);

        cobrar.IsAlCorriente = true;
        await cobrar.RefreshAsync();
        // Solo la segunda familia de la casa compartida: esa casa paga una sola cuota, a nombre de la otra.
        Assert.Equal("Ramírez Pérez", Assert.Single(cobrar.Rows).Familia);

        // Desmarcar el filtro activo no lo apaga: siempre hay uno elegido.
        cobrar.IsAlCorriente = false;
        Assert.True(cobrar.IsAlCorriente);

        cobrar.IsTodos = true;
        cobrar.Search = "RAMON torres";
        await cobrar.RefreshAsync();
        Assert.Single(cobrar.Rows);
    }
}
