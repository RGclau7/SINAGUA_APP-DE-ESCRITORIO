using Avalonia.Headless.XUnit;
using Sinagua.Core.Api;
using Sinagua.Core.Tests;
using Sinagua.Desktop.ViewModels;

namespace Sinagua.Desktop.Tests;

/// <summary>Superadministrador: estadísticas de una comunidad (con PDF) y comparar comunidades.</summary>
public class CommunityStatsTests
{
    internal static CommunityStats Stats() => new(
        new StatsPeriodo(6, "2026-06-01", "2026-11-12", "Junio 2026 a noviembre 2026"),
        new StatsResumen(SaldoCents: 3_600_000, CuotasCents: 4_500_000, ExtrasCents: 250_000, GastadoCents: 1_150_000, Recibos: 300,
            PorCobrarCents: 900_000, VencidoCents: 450_000),
        new StatsFamilias(42, 36, 6, 86),
        [
            new StatsMes(2026, 6, "Junio 2026", 700_000, 0, 150_000),
            new StatsMes(2026, 7, "Julio 2026", 780_000, 50_000, 300_000),
            new StatsMes(2026, 8, "Agosto 2026", 760_000, 0, 120_000),
            new StatsMes(2026, 9, "Septiembre 2026", 820_000, 100_000, 400_000),
            new StatsMes(2026, 10, "Octubre 2026", 800_000, 100_000, 100_000),
            new StatsMes(2026, 11, "Noviembre 2026", 640_000, 0, 80_000),
        ],
        [new StatsFondo("Cuotas del agua", 3_200_000), new StatsFondo("Baños comunitarios", 400_000)],
        [new StatsGastoFondo("Cuotas del agua", 1_050_000, 9), new StatsGastoFondo("Baños comunitarios", 100_000, 2)],
        [new StatsCobrador("José Núñez", 3_000_000, 200), new StatsCobrador("Ana Pérez", 1_500_000, 100)],
        [new StatsDeudor("Familia Ramírez", "Calle Morelos 4", 3, 45_000), new StatsDeudor("Familia Soto", null, 1, 15_000)]);

    [AvaloniaFact]
    public async Task Detail_opens_on_statistics_with_totals_chart_and_lists()
    {
        var api = CommunityDetailTests.Api();
        var id = api.Communities[0].Id;
        api.CommunityStats[id] = Stats();
        var vm = new CommunitiesViewModel(api);
        await vm.RefreshAsync();
        vm.OpenDetail(vm.Communities.Single());
        await vm.Detail!.LoadAsync();
        var s = vm.Detail.Stats;

        Assert.Equal("$36,000.00", s.SaldoText);
        Assert.Equal("$47,500.00", s.IngresosText);
        Assert.Equal("300 recibos", s.RecibosText);
        Assert.Equal("$11,500.00", s.GastadoText);
        Assert.Equal("Quedó $36,000.00 en el periodo", s.DiferenciaText);
        Assert.Equal("$9,000.00", s.PorCobrarText);
        Assert.Equal("$4,500.00 ya vencido", s.VencidoText);
        Assert.Equal("86%", s.PorcentajeText);
        Assert.Equal("36 de 42 familias al corriente · 6 con adeudo vencido", s.FamiliasText);

        Assert.Equal(["Jun", "Jul", "Ago", "Sep", "Oct", "Nov"], s.Bars.Select(b => b.Label));
        var sep = s.Bars[3];
        Assert.Equal(CommunityStatsViewModel.ChartHeight, sep.IngresoHeight); // el mes más alto llena la gráfica
        Assert.True(sep.GastoHeight < sep.IngresoHeight);
        Assert.Contains("Se gastó $4,000.00", sep.Tip);

        Assert.Equal(2, s.Fondos.Count);
        Assert.Equal("José Núñez", s.Cobradores[0].Name);
        Assert.Equal("200 recibos", s.Cobradores[0].Detail);
        Assert.Equal("Calle Morelos 4 · 3 cargos vencidos", s.Deudores[0].Detail);
        Assert.Equal("1 cargo vencido", s.Deudores[1].Detail);

        s.IsMeses12 = true;
        await s.LoadAsync();
        Assert.Contains(12, api.StatsMonthsAsked);
    }

    [AvaloniaFact]
    public async Task Statistics_pdf_has_summary_and_tables()
    {
        var api = CommunityDetailTests.Api();
        api.CommunityStats[api.Communities[0].Id] = Stats();
        var vm = new CommunitiesViewModel(api);
        await vm.RefreshAsync();
        vm.OpenDetail(vm.Communities.Single());
        await vm.Detail!.LoadAsync();

        var pdf = vm.Detail.Stats.BuildPdf()!;
        Assert.Equal("Estadísticas de El Salto", pdf.Title);
        Assert.Equal("Junio 2026 a noviembre 2026", pdf.Subtitle);
        Assert.Contains(("Familias al corriente", "36 de 42 (86%)"), pdf.Summary);
        Assert.Equal(["Por mes", "Saldo de cada fondo (hoy)", "Gastos por fondo", "Cobrado por persona",
            "Familias que más deben (adeudo vencido)"], pdf.Tables.Select(t => t.Title));
        // Las gráficas también van en el PDF.
        Assert.Equal(["Lo que entró y se gastó cada mes", "Familias al corriente (86%)", "Saldo de cada fondo (hoy)", "Cobrado por persona"],
            pdf.Charts!.Select(c => c.Title));
        Assert.Equal([700_000L, 830_000, 760_000, 920_000, 900_000, 640_000], pdf.Charts[0].Series[0].Values);
        Assert.Equal("$9,200", pdf.Charts[0].Format!(920_000));
        Assert.Equal(["Total", "$45,000.00", "$2,500.00", "$11,500.00", "$36,000.00"], pdf.Tables[0].Total);
        var bytes = Sinagua.Desktop.Services.ReportPdf.Create(pdf);
        Assert.NotEmpty(bytes);
        if (Environment.GetEnvironmentVariable("SINAGUA_SNAPSHOTS") is { } dir)
            File.WriteAllBytes(Path.Combine(dir, "estadisticas-comunidad.pdf"), bytes);
    }

    [AvaloniaFact]
    public async Task Without_internet_statistics_say_so()
    {
        var api = CommunityDetailTests.Api();
        var vm = new CommunitiesViewModel(api);
        await vm.RefreshAsync();
        api.Offline = true;
        vm.OpenDetail(vm.Communities.Single());
        await vm.Detail!.Stats.LoadAsync();
        Assert.Equal("Sin conexión: para ver las estadísticas se necesita internet.", vm.Detail.Stats.Status);
        Assert.False(vm.Detail.Stats.PdfCommand.CanExecute(null));
    }

    internal static void AddComparison(FakeApi api)
    {
        var salto = api.Communities[0].Id;
        api.Comparison.Add(new CommunityComparison(salto, "El Salto", "Dolores Hidalgo", true, 42, 36, 86, 640_000, 4_500_000, 250_000, 1_150_000, 3_600_000, 450_000));
        api.Comparison.Add(new CommunityComparison(Guid.NewGuid(), "La Cañada", "San Miguel de Allende", true, 18, 9, 50, 200_000, 1_600_000, 0, 900_000, -50_000, 600_000));
        api.Comparison.Add(new CommunityComparison(Guid.NewGuid(), "Nueva", "Dolores Hidalgo", false, 0, 0, 0, 0, 0, 0, 0, 0, 0));
    }

    [AvaloniaFact]
    public async Task Compare_communities_sorts_totals_pdf_and_opens_detail()
    {
        var api = CommunityDetailTests.Api();
        AddComparison(api);
        var vm = new CommunitiesViewModel(api);
        await vm.RefreshAsync();

        vm.OpenCompareCommand.Execute(null);
        var c = vm.Compare!;
        await c.LoadAsync();
        Assert.True(vm.IsCompareVisible);
        Assert.False(vm.IsTableVisible);

        Assert.Equal(["El Salto", "La Cañada", "Nueva"], c.Rows.Select(r => r.Name));
        Assert.Equal("3 comunidades", c.Status);
        Assert.Equal("75%", c.PromedioText); // 45 de 60 familias
        Assert.Equal("$63,500.00", c.TotalCobradoText);
        Assert.Equal("$35,500.00", c.TotalSaldoText);
        Assert.Equal("$10,500.00", c.TotalVencidoText);
        var canada = c.Rows[1];
        Assert.True(canada.SaldoNegativo);
        Assert.True(canada.PorcentajeBajo);
        Assert.Equal("—", c.Rows[2].Porcentaje);

        c.Sort = "Adeudo vencido";
        Assert.Equal("La Cañada", c.Rows[0].Name);
        c.Sort = "% al corriente";
        Assert.Equal("El Salto", c.Rows[0].Name);

        var pdf = c.BuildPdf();
        Assert.Equal("Comparar comunidades", pdf.Title);
        Assert.Equal(3, pdf.Tables[0].Rows.Count);
        Assert.Equal(3, pdf.Charts!.Count);
        var bytes = Sinagua.Desktop.Services.ReportPdf.Create(pdf);
        Assert.NotEmpty(bytes);
        if (Environment.GetEnvironmentVariable("SINAGUA_SNAPSHOTS") is { } dir)
            File.WriteAllBytes(Path.Combine(dir, "comparar-comunidades.pdf"), bytes);

        c.IsMeses6 = true;
        await c.LoadAsync();
        Assert.Contains(6, api.StatsMonthsAsked);

        // Clic en El Salto: su detalle; al volver, regresa a la comparación.
        c.Rows.First(r => r.Name == "El Salto").OpenCommand.Execute(null);
        Assert.True(vm.IsDetailOpen);
        Assert.False(vm.IsCompareVisible);
        vm.Detail!.BackCommand.Execute(null);
        Assert.True(vm.IsCompareVisible);
        c.BackCommand.Execute(null);
        Assert.True(vm.IsTableVisible);
    }
}
