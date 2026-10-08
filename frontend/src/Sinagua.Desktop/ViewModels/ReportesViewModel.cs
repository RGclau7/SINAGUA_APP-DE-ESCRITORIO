using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Sinagua.Core.Auth;
using Sinagua.Core.Reportes;
using Sinagua.Core.Sync;
using Sinagua.Desktop.Services;

namespace Sinagua.Desktop.ViewModels;

public record ReporteOpcion(TipoReporte Tipo, string Titulo, string Descripcion, bool UsaPeriodo = true);

public record ResumenDato(string Etiqueta, string Valor);

/// <summary>
/// Reportes (M12): se elige el periodo y el reporte, y se abre o guarda en PDF. Arriba, en
/// pantalla, lo que entró y salió en el periodo.
/// </summary>
public partial class ReportesViewModel : ViewModelBase
{
    private readonly ReportesDirectory _reportes;
    private readonly UserSession _session;
    private readonly TimeProvider _time;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PeriodoLabel))]
    private DateOnly? _desde;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PeriodoLabel))]
    private DateOnly? _hasta;

    [ObservableProperty]
    private string? _message;

    public ReportesViewModel(ReportesDirectory reportes, UserSession session, SyncService sync, TimeProvider? time = null)
    {
        _reportes = reportes;
        _session = session;
        _time = time ?? TimeProvider.System;
        EsteMes();
        sync.Completed += (_, _) => Dispatcher.UIThread.Post(() => _ = RefreshAsync());
    }

    public static ReporteOpcion[] Opciones { get; } =
    [
        new(TipoReporte.Resumen, "Resumen del periodo", "Lo que entró (cuotas, multas, ingresos extras), lo que salió y el saldo de cada fondo."),
        new(TipoReporte.Cobradores, "Cobranza por cobrador", "Cuánto cobró cada quien, cuánto entregó, las diferencias y lo que tiene por entregar."),
        new(TipoReporte.Adeudos, "Adeudos", "Los titulares que deben hoy, cuánto y desde cuándo.", UsaPeriodo: false),
        new(TipoReporte.Gastos, "Gastos", "Cada gasto del periodo, de qué fondo salió y si tiene comprobante."),
        new(TipoReporte.Ingresos, "Ingresos extras", "Cada ingreso extra del periodo por categoría."),
    ];

    public ObservableCollection<ResumenDato> Resumen { get; } = [];

    public string PeriodoLabel => Desde is { } d && Hasta is { } h ? ReportesDirectory.Periodo(d, h) : "Elija las fechas";

    private DateOnly Today => DateOnly.FromDateTime(_time.GetLocalNow().Date);

    private bool _settingPeriodo;

    partial void OnDesdeChanged(DateOnly? value)
    {
        if (!_settingPeriodo) _ = RefreshAsync();
    }

    partial void OnHastaChanged(DateOnly? value)
    {
        if (!_settingPeriodo) _ = RefreshAsync();
    }

    [RelayCommand]
    private void EsteMes() => SetPeriodo(new DateOnly(Today.Year, Today.Month, 1), new DateOnly(Today.Year, Today.Month, 1).AddMonths(1).AddDays(-1));

    [RelayCommand]
    private void MesPasado()
    {
        var inicio = new DateOnly(Today.Year, Today.Month, 1).AddMonths(-1);
        SetPeriodo(inicio, inicio.AddMonths(1).AddDays(-1));
    }

    [RelayCommand]
    private void EsteAnio() => SetPeriodo(new DateOnly(Today.Year, 1, 1), new DateOnly(Today.Year, 12, 31));

    private void SetPeriodo(DateOnly desde, DateOnly hasta)
    {
        _settingPeriodo = true;
        Desde = desde;
        Hasta = hasta;
        _settingPeriodo = false;
        _ = RefreshAsync();
    }

    public async Task RefreshAsync()
    {
        if (Desde is not { } d)
        {
            return;
        }

        var reporte = await _reportes.CreateAsync(_session, TipoReporte.Resumen, d, Hasta ?? d);
        Resumen.Clear();
        foreach (var (etiqueta, valor) in reporte.Resumen)
        {
            Resumen.Add(new ResumenDato(etiqueta, valor));
        }
    }

    /// <summary>El reporte en PDF (para abrirlo o guardarlo).</summary>
    public async Task<(byte[] Pdf, string FileName)?> PdfAsync(ReporteOpcion opcion)
    {
        if (Desde is not { } d)
        {
            Message = "Elija las fechas del reporte.";
            return null;
        }

        Message = null;
        var r = await _reportes.CreateAsync(_session, opcion.Tipo, d, Hasta ?? d);
        var pdf = ReportPdf.Create(ToPdf(r, _session.CommunityName));
        return (pdf, r.FileName);
    }

    public static PdfReport ToPdf(Reporte r, string? community) => new(r.Titulo, r.Periodo, r.Resumen,
        r.Tablas.Select(t => new PdfTable(t.Titulo, t.Columnas, t.Anchos, t.Derecha, t.Filas, t.Total)).ToList(), null, community, r.Nota);

    [RelayCommand]
    private async Task AbrirAsync(ReporteOpcion? opcion)
    {
        if (opcion is null || await PdfAsync(opcion) is not { } file)
        {
            return;
        }

        try
        {
            var folder = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "SINAGUA");
            System.IO.Directory.CreateDirectory(folder);
            var path = System.IO.Path.Combine(folder, file.FileName);
            await System.IO.File.WriteAllBytesAsync(path, file.Pdf);
            FileOpener.Open(path);
            Message = $"Se abrió «{file.FileName}»; imprímalo desde el visor (Cmd+P o Ctrl+P).";
        }
        catch (Exception ex)
        {
            Message = $"No se pudo abrir el reporte: {ex.Message}";
        }
    }
}
