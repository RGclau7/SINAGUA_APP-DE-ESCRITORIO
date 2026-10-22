using System.Text;
using Avalonia.Headless.XUnit;
using Sinagua.Core.Auth;
using Sinagua.Core.Reportes;
using Sinagua.Core.Sync;
using Sinagua.Core.Tests;
using Sinagua.Desktop.Services;
using Sinagua.Desktop.ViewModels;

namespace Sinagua.Desktop.Tests;

public class ReportesTests
{
    private static readonly UserSession Admin = new(Guid.NewGuid(), "Ana López", "a@x.mx", Panels.Admin, [Panels.Admin], Guid.NewGuid(), "San Isidro", false);

    [AvaloniaFact]
    public async Task Every_report_is_built_for_the_period()
    {
        using var db = new TestDb();
        await AlertasTests.SeedAsync(db, Admin);
        var reportes = new ReportesDirectory(db);
        var desde = DateOnly.FromDateTime(DateTime.Today).AddDays(-30);
        var hasta = DateOnly.FromDateTime(DateTime.Today);

        var resumen = await reportes.CreateAsync(Admin, TipoReporte.Resumen, desde, hasta);
        // Cobros $450 + ingresos extras $1,105 entraron; salió el gasto de $95.
        Assert.Equal(("Entró", "$1,555.00"), resumen.Resumen[0]);
        Assert.Equal(("Salió", "$95.00"), resumen.Resumen[1]);

        var cobradores = await reportes.CreateAsync(Admin, TipoReporte.Cobradores, desde, hasta);
        var jose = cobradores.Tablas[0].Filas.Single(f => f[0] == "José Martínez");
        Assert.Equal(["José Martínez", "2", "$300.00", "$250.00", "-$50.00", "$0.00"], jose);

        var adeudos = await reportes.CreateAsync(Admin, TipoReporte.Adeudos, desde, hasta);
        Assert.Equal(4, adeudos.Tablas[0].Filas.Count);

        foreach (var tipo in Enum.GetValues<TipoReporte>())
        {
            var r = await reportes.CreateAsync(Admin, tipo, desde, hasta);
            var pdf = ReportPdf.Create(ReportesViewModel.ToPdf(r, "San Isidro"));
            Assert.Equal("%PDF", Encoding.ASCII.GetString(pdf, 0, 4));
            if (Environment.GetEnvironmentVariable("SINAGUA_SNAPSHOTS") is { } dir)
            {
                Directory.CreateDirectory(dir);
                File.WriteAllBytes(Path.Combine(dir, $"reporte-{tipo.ToString().ToLowerInvariant()}.pdf"), pdf);
            }
        }
    }

    [Fact]
    public void Period_reads_like_people_say_it()
    {
        Assert.Equal("Octubre 2026", ReportesDirectory.Periodo(new DateOnly(2026, 10, 1), new DateOnly(2026, 10, 31)));
        Assert.Equal("Año 2026", ReportesDirectory.Periodo(new DateOnly(2026, 1, 1), new DateOnly(2026, 12, 31)));
        Assert.Equal("01/10/2026 al 15/10/2026", ReportesDirectory.Periodo(new DateOnly(2026, 10, 1), new DateOnly(2026, 10, 15)));
    }

    [AvaloniaFact]
    public async Task Screen_shows_the_period_numbers()
    {
        using var db = new TestDb();
        await AlertasTests.SeedAsync(db, Admin);
        var vm = new ReportesViewModel(new ReportesDirectory(db), Admin, new SyncService(db, new FakeApi { Offline = true }, []));
        await vm.RefreshAsync();

        Assert.Equal(4, vm.Resumen.Count);
        Assert.NotNull(await vm.PdfAsync(ReportesViewModel.Opciones[0]));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => new ReportesDirectory(db).CreateAsync(EntregasTests.Jose, TipoReporte.Resumen, DateOnly.MinValue, DateOnly.MaxValue));
    }
}
