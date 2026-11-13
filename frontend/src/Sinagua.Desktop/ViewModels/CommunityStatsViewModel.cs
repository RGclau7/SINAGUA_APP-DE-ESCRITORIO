using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Sinagua.Core.Api;
using Sinagua.Core.Padron;
using Sinagua.Desktop.Services;

namespace Sinagua.Desktop.ViewModels;

/// <summary>
/// Superadministrador: estadísticas de una comunidad (pestaña del detalle). Cuánto se cobró y se
/// gastó cada mes, el saldo de cada fondo, cuántas familias están al corriente, quién cobró y las
/// familias que más deben, con el reporte en PDF (con gráficas). Solo totales: no se ve ningún recibo.
/// </summary>
public partial class CommunityStatsViewModel : ViewModelBase
{
    /// <summary>Alto máximo de una barra de la gráfica, en píxeles.</summary>
    public const double ChartHeight = 150;

    private readonly ISinaguaApi _api;
    private readonly Func<Guid> _communityId;
    private readonly Func<string> _communityName;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasStats), nameof(PeriodoText), nameof(SaldoText), nameof(IngresosText), nameof(IngresosDetail),
        nameof(GastadoText), nameof(DiferenciaText), nameof(DiferenciaNegativa), nameof(PorCobrarText), nameof(VencidoText),
        nameof(FamiliasText), nameof(PorcentajeText), nameof(PorcentajeWidth), nameof(RecibosText), nameof(HasDeudores),
        nameof(HasCobradores), nameof(HasGastosPorFondo))]
    [NotifyCanExecuteChangedFor(nameof(PdfCommand))]
    private CommunityStats? _stats;

    [ObservableProperty] private string? _status;

    [ObservableProperty] private bool _isLoading;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsMeses3), nameof(IsMeses6), nameof(IsMeses12))]
    private int _meses = 6;

    [ObservableProperty] private string? _message;

    public CommunityStatsViewModel(ISinaguaApi api, Func<Guid> communityId, Func<string> communityName)
    {
        _api = api;
        _communityId = communityId;
        _communityName = communityName;
    }

    public ObservableCollection<MonthBarViewModel> Bars { get; } = [];

    public ObservableCollection<StatLine> Fondos { get; } = [];

    public ObservableCollection<StatLine> GastosPorFondo { get; } = [];

    public ObservableCollection<StatLine> Cobradores { get; } = [];

    public ObservableCollection<StatLine> Deudores { get; } = [];

    public bool HasStats => Stats is not null;

    public bool IsMeses3 { get => Meses == 3; set { if (value) Meses = 3; } }

    public bool IsMeses6 { get => Meses == 6; set { if (value) Meses = 6; } }

    public bool IsMeses12 { get => Meses == 12; set { if (value) Meses = 12; } }

    partial void OnMesesChanged(int value) => _ = LoadAsync();

    private StatsResumen R => Stats?.Resumen ?? new StatsResumen(0, 0, 0, 0, 0, 0, 0);

    public string PeriodoText => Stats?.Periodo.Texto ?? "";

    public string SaldoText => PadronDirectory.Money(R.SaldoCents);

    public string IngresosText => PadronDirectory.Money(R.CuotasCents + R.ExtrasCents);

    public string IngresosDetail => $"Cuotas {PadronDirectory.Money(R.CuotasCents)} · Extras {PadronDirectory.Money(R.ExtrasCents)}";

    public string GastadoText => PadronDirectory.Money(R.GastadoCents);

    public bool DiferenciaNegativa => R.CuotasCents + R.ExtrasCents - R.GastadoCents < 0;

    public string DiferenciaText => "Quedó " + PadronDirectory.Money(R.CuotasCents + R.ExtrasCents - R.GastadoCents) + " en el periodo";

    public string PorCobrarText => PadronDirectory.Money(R.PorCobrarCents);

    public string VencidoText => $"{PadronDirectory.Money(R.VencidoCents)} ya vencido";

    public string RecibosText => R.Recibos == 1 ? "1 recibo" : $"{R.Recibos} recibos";

    public string FamiliasText => Stats?.Familias is { } f
        ? $"{f.AlCorriente} de {f.Total} familias al corriente · {f.ConAdeudo} con adeudo vencido"
        : "";

    public string PorcentajeText => $"{Stats?.Familias.PorcentajeAlCorriente ?? 0}%";

    /// <summary>Ancho de la barra de "% al corriente" (sobre 260 px).</summary>
    public double PorcentajeWidth => 260 * (Stats?.Familias.PorcentajeAlCorriente ?? 0) / 100.0;

    public bool HasDeudores => Deudores.Count > 0;

    public bool HasCobradores => Cobradores.Count > 0;

    public bool HasGastosPorFondo => GastosPorFondo.Count > 0;

    [RelayCommand]
    public async Task LoadAsync()
    {
        IsLoading = true;
        Status = null;
        try
        {
            Fill(await _api.GetCommunityStatsAsync(_communityId(), Meses));
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            Status = "Sin conexión: para ver las estadísticas se necesita internet.";
        }
        catch (ApiException ex)
        {
            Status = ex.Message;
        }
        finally
        {
            IsLoading = false;
        }
    }

    private void Fill(CommunityStats s)
    {
        Bars.Clear();
        var max = Math.Max(1, s.Meses.Select(m => Math.Max(m.CuotasCents + m.ExtrasCents, m.GastadoCents)).DefaultIfEmpty(0).Max());
        foreach (var m in s.Meses)
        {
            Bars.Add(new MonthBarViewModel(m, max));
        }

        Replace(Fondos, s.Fondos.Select(f => new StatLine(f.Nombre, PadronDirectory.Money(f.SaldoCents), null, f.SaldoCents < 0)));
        Replace(GastosPorFondo, s.GastosPorFondo.Select(g => new StatLine(g.Nombre, PadronDirectory.Money(g.GastadoCents),
            g.Gastos == 1 ? "1 gasto" : $"{g.Gastos} gastos")));
        Replace(Cobradores, s.Cobradores.Select(c => new StatLine(c.Nombre, PadronDirectory.Money(c.CobradoCents),
            c.Recibos == 1 ? "1 recibo" : $"{c.Recibos} recibos")));
        Replace(Deudores, s.Deudores.Select(d => new StatLine(d.Familia, PadronDirectory.Money(d.AdeudoCents),
            string.Join(" · ", new[] { d.Domicilio, d.Cargos == 1 ? "1 cargo vencido" : $"{d.Cargos} cargos vencidos" }.Where(x => !string.IsNullOrWhiteSpace(x))), true)));

        Stats = s;
    }

    private static void Replace(ObservableCollection<StatLine> target, IEnumerable<StatLine> items)
    {
        target.Clear();
        foreach (var i in items)
        {
            target.Add(i);
        }
    }

    private bool CanPdf() => Stats is not null;

    /// <summary>Abre las estadísticas en PDF en el visor del equipo (de ahí se guardan o imprimen).</summary>
    [RelayCommand(CanExecute = nameof(CanPdf))]
    private void Pdf()
    {
        if (BuildPdf() is not { } report) return;
        try
        {
            var name = $"Estadísticas {_communityName()} {DateTime.Now:yyyy-MM-dd}.pdf";
            ReportPdf.OpenTemp(report, string.Concat(name.Split(System.IO.Path.GetInvalidFileNameChars())));
            Message = "Se abrió el PDF; desde el visor se guarda o se imprime (Cmd+P o Ctrl+P).";
        }
        catch (Exception ex)
        {
            Message = $"No se pudo abrir el PDF: {ex.Message}";
        }
    }

    /// <summary>El reporte en PDF con los mismos datos que se ven en pantalla.</summary>
    public PdfReport? BuildPdf()
    {
        if (Stats is not { } s) return null;
        var r = s.Resumen;
        string M(long c) => PadronDirectory.Money(c);

        var tables = new List<PdfTable>
        {
            new("Por mes", ["Mes", "Cuotas", "Ingresos extras", "Gastado", "Quedó"], [3, 2, 2, 2, 2], [false, true, true, true, true],
                s.Meses.Select(m => new[] { m.Label, M(m.CuotasCents), M(m.ExtrasCents), M(m.GastadoCents), M(m.CuotasCents + m.ExtrasCents - m.GastadoCents) }).ToList(),
                ["Total", M(r.CuotasCents), M(r.ExtrasCents), M(r.GastadoCents), M(r.CuotasCents + r.ExtrasCents - r.GastadoCents)]),
            new("Saldo de cada fondo (hoy)", ["Fondo", "Saldo"], [4, 2], [false, true],
                s.Fondos.Select(f => new[] { f.Nombre, M(f.SaldoCents) }).ToList(), ["Total", M(r.SaldoCents)]),
        };
        if (s.GastosPorFondo.Count > 0)
        {
            tables.Add(new("Gastos por fondo", ["Fondo", "Gastos", "Gastado"], [4, 1, 2], [false, true, true],
                s.GastosPorFondo.Select(g => new[] { g.Nombre, g.Gastos.ToString(), M(g.GastadoCents) }).ToList()));
        }
        if (s.Cobradores.Count > 0)
        {
            tables.Add(new("Cobrado por persona", ["Quién cobró", "Recibos", "Cobrado"], [4, 1, 2], [false, true, true],
                s.Cobradores.Select(c => new[] { c.Nombre, c.Recibos.ToString(), M(c.CobradoCents) }).ToList()));
        }
        if (s.Deudores.Count > 0)
        {
            tables.Add(new("Familias que más deben (adeudo vencido)", ["Familia", "Domicilio", "Cargos", "Debe"], [3, 3, 1, 2], [false, false, true, true],
                s.Deudores.Select(d => new[] { d.Familia, d.Domicilio ?? "", d.Cargos.ToString(), M(d.AdeudoCents) }).ToList()));
        }

        return new PdfReport($"Estadísticas de {_communityName()}", s.Periodo.Texto,
        [
            ("Saldo de la comunidad (hoy)", M(r.SaldoCents)),
            ("Cuotas cobradas", $"{M(r.CuotasCents)} ({r.Recibos} recibos)"),
            ("Ingresos extras", M(r.ExtrasCents)),
            ("Gastado", M(r.GastadoCents)),
            ("Por cobrar (hoy)", M(r.PorCobrarCents)),
            ("Adeudo vencido (hoy)", M(r.VencidoCents)),
            ("Familias al corriente", $"{s.Familias.AlCorriente} de {s.Familias.Total} ({s.Familias.PorcentajeAlCorriente}%)"),
        ], tables, null, _communityName(),
            "Un adeudo está vencido cuando ya pasó el día límite de pago del mes siguiente. Solo totales; los recibos están en la app de la comunidad.",
            Charts(s));
    }

    /// <summary>Colores de las gráficas del PDF (los mismos tonos que en pantalla).</summary>
    internal const uint Azul = 0x0B6FA4;
    internal const uint Ambar = 0xC27C0E;
    internal const uint Verde = 0x2E8B57;
    internal const uint Rojo = 0xC0392B;

    /// <summary>Pesos sin centavos para las gráficas: "$12,500".</summary>
    internal static string Pesos(long cents)
        => (cents < 0 ? "-$" : "$") + (Math.Abs(cents) / 100m).ToString("N0", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Las gráficas del PDF: por mes, familias al corriente, fondos y quién cobró.</summary>
    private static List<PdfChart> Charts(CommunityStats s)
    {
        var charts = new List<PdfChart>
        {
            new("Lo que entró y se gastó cada mes", s.Meses.Select(m => m.Label).ToList(),
            [
                new PdfSeries("Entró", s.Meses.Select(m => m.CuotasCents + m.ExtrasCents).ToList(), Azul),
                new PdfSeries("Se gastó", s.Meses.Select(m => m.GastadoCents).ToList(), Ambar),
            ], Format: Pesos),
            new($"Familias al corriente ({s.Familias.PorcentajeAlCorriente}%)", ["Al corriente", "Con adeudo vencido"],
                [new PdfSeries("Familias", [s.Familias.AlCorriente, s.Familias.ConAdeudo], Verde)], Horizontal: true),
        };
        if (s.Fondos.Count > 0)
        {
            charts.Add(new("Saldo de cada fondo (hoy)", s.Fondos.Select(f => f.Nombre).ToList(),
                [new PdfSeries("Saldo", s.Fondos.Select(f => f.SaldoCents).ToList(), Azul)], Horizontal: true, Format: Pesos));
        }
        if (s.Cobradores.Count > 0)
        {
            charts.Add(new("Cobrado por persona", s.Cobradores.Select(c => c.Nombre).ToList(),
                [new PdfSeries("Cobrado", s.Cobradores.Select(c => c.CobradoCents).ToList(), Azul)], Horizontal: true, Format: Pesos));
        }
        return charts;
    }
}

/// <summary>Un mes de la gráfica: barra de lo que entró y barra de lo que se gastó.</summary>
public class MonthBarViewModel(StatsMes mes, long max)
{
    private static readonly string[] Short = ["Ene", "Feb", "Mar", "Abr", "May", "Jun", "Jul", "Ago", "Sep", "Oct", "Nov", "Dic"];

    public StatsMes Mes { get; } = mes;

    public string Label => Mes.Month is >= 1 and <= 12 ? Short[Mes.Month - 1] : Mes.Label;

    public long IngresoCents => Mes.CuotasCents + Mes.ExtrasCents;

    public double IngresoHeight => Math.Max(IngresoCents > 0 ? 2 : 0, CommunityStatsViewModel.ChartHeight * IngresoCents / max);

    public double GastoHeight => Math.Max(Mes.GastadoCents > 0 ? 2 : 0, CommunityStatsViewModel.ChartHeight * Mes.GastadoCents / max);

    public string Tip => $"{Mes.Label}\nEntró {PadronDirectory.Money(IngresoCents)} (cuotas {PadronDirectory.Money(Mes.CuotasCents)}, extras {PadronDirectory.Money(Mes.ExtrasCents)})\nSe gastó {PadronDirectory.Money(Mes.GastadoCents)}";
}

/// <summary>Un renglón de una lista de estadísticas: nombre, cantidad, detalle y si va en rojo.</summary>
public record StatLine(string Name, string Value, string? Detail = null, bool Negative = false, double BarWidth = 0)
{
    public bool HasDetail => !string.IsNullOrEmpty(Detail);
}
