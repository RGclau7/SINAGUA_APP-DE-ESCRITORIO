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
/// Superadministrador: todas las comunidades lado a lado (familias, % al corriente, cobrado, gastado,
/// saldo y adeudo vencido), con orden y reporte en PDF con gráficas.
/// </summary>
public partial class CommunitiesCompareViewModel : ViewModelBase
{
    public static readonly string[] SortOptions = ["Nombre", "% al corriente", "Cobrado", "Adeudo vencido", "Saldo"];

    private readonly ISinaguaApi _api;
    private readonly CommunitiesViewModel _owner;
    private List<CommunityComparison> _all = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsMeses3), nameof(IsMeses6), nameof(IsMeses12), nameof(PeriodoText))]
    private int _meses = 12;

    [ObservableProperty] private string _sort = "Nombre";

    [ObservableProperty] private string _status = "Cargando…";

    [ObservableProperty] private string? _message;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TotalCobradoText), nameof(TotalGastadoText), nameof(TotalSaldoText), nameof(TotalVencidoText),
        nameof(TotalFamiliasText), nameof(PromedioText))]
    [NotifyCanExecuteChangedFor(nameof(PdfCommand))]
    private bool _hasRows;

    public CommunitiesCompareViewModel(ISinaguaApi api, CommunitiesViewModel owner)
    {
        _api = api;
        _owner = owner;
    }

    public ObservableCollection<CompareRowViewModel> Rows { get; } = [];

    public IReadOnlyList<string> Sorts => SortOptions;

    public bool IsMeses3 { get => Meses == 3; set { if (value) Meses = 3; } }

    public bool IsMeses6 { get => Meses == 6; set { if (value) Meses = 6; } }

    public bool IsMeses12 { get => Meses == 12; set { if (value) Meses = 12; } }

    public string PeriodoText => Meses == 1 ? "Último mes" : $"Últimos {Meses} meses (incluido este)";

    partial void OnMesesChanged(int value) => _ = LoadAsync();

    partial void OnSortChanged(string value) => Apply();

    public string TotalCobradoText => PadronDirectory.Money(_all.Sum(c => c.CuotasCents + c.ExtrasCents));

    public string TotalGastadoText => PadronDirectory.Money(_all.Sum(c => c.GastadoCents));

    public string TotalSaldoText => PadronDirectory.Money(_all.Sum(c => c.SaldoCents));

    public string TotalVencidoText => PadronDirectory.Money(_all.Sum(c => c.VencidoCents));

    public string TotalFamiliasText => $"{_all.Sum(c => c.Familias)} familias en {_all.Count} comunidades";

    /// <summary>De todas las familias, cuántas están al corriente.</summary>
    public string PromedioText
    {
        get
        {
            var total = _all.Sum(c => c.Familias);
            return total == 0 ? "0%" : $"{(int)Math.Round(_all.Sum(c => c.AlCorriente) * 100.0 / total)}%";
        }
    }

    [RelayCommand]
    public async Task LoadAsync()
    {
        Status = "Cargando…";
        try
        {
            _all = (await _api.CompareCommunitiesAsync(Meses)).ToList();
            Apply();
            Status = _all.Count switch { 0 => "Todavía no hay comunidades.", 1 => "1 comunidad", var n => $"{n} comunidades" };
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            Status = "Sin conexión: para comparar comunidades se necesita internet.";
        }
        catch (ApiException ex)
        {
            Status = ex.Message;
        }
        HasRows = false;
        HasRows = Rows.Count > 0;
    }

    private void Apply()
    {
        IEnumerable<CommunityComparison> sorted = Sort switch
        {
            "% al corriente" => _all.OrderByDescending(c => c.PorcentajeAlCorriente).ThenBy(c => c.Name),
            "Cobrado" => _all.OrderByDescending(c => c.CuotasCents + c.ExtrasCents),
            "Adeudo vencido" => _all.OrderByDescending(c => c.VencidoCents),
            "Saldo" => _all.OrderByDescending(c => c.SaldoCents),
            _ => _all.OrderBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase),
        };
        var max = Math.Max(1, _all.Select(c => c.CuotasCents + c.ExtrasCents).DefaultIfEmpty(0).Max());
        Rows.Clear();
        foreach (var c in sorted)
        {
            Rows.Add(new CompareRowViewModel(c, max, this));
        }
    }

    [RelayCommand]
    private void Back() => _owner.CloseCompare();

    internal void Open(CompareRowViewModel row) => _owner.OpenDetailById(row.Data.Id);

    private bool CanPdf() => HasRows;

    [RelayCommand(CanExecute = nameof(CanPdf))]
    private void Pdf()
    {
        try
        {
            ReportPdf.OpenTemp(BuildPdf(), $"Comparar comunidades {DateTime.Now:yyyy-MM-dd}.pdf");
            Message = "Se abrió el PDF; desde el visor se guarda o se imprime (Cmd+P o Ctrl+P).";
        }
        catch (Exception ex)
        {
            Message = $"No se pudo abrir el PDF: {ex.Message}";
        }
    }

    public PdfReport BuildPdf()
    {
        string M(long c) => PadronDirectory.Money(c);
        var rows = Rows.Select(r => new[]
        {
            r.Data.Name, r.Data.Familias.ToString(), $"{r.Data.PorcentajeAlCorriente}%", M(r.Data.CuotasCents + r.Data.ExtrasCents),
            M(r.Data.GastadoCents), M(r.Data.SaldoCents), M(r.Data.VencidoCents),
        }).ToList();
        return new PdfReport("Comparar comunidades", PeriodoText,
        [
            ("Comunidades", _all.Count.ToString()),
            ("Familias", $"{_all.Sum(c => c.Familias)} ({PromedioText} al corriente)"),
            ("Cobrado (cuotas y extras)", TotalCobradoText),
            ("Gastado", TotalGastadoText),
            ("Saldo de todas (hoy)", TotalSaldoText),
            ("Adeudo vencido (hoy)", TotalVencidoText),
        ],
        [
            new PdfTable(null, ["Comunidad", "Familias", "Al corriente", "Cobrado", "Gastado", "Saldo", "Vencido"],
                [3, 1.2f, 1.3f, 2, 2, 2, 2], [false, true, true, true, true, true, true], rows,
                ["Total", _all.Sum(c => c.Familias).ToString(), PromedioText, TotalCobradoText, TotalGastadoText, TotalSaldoText, TotalVencidoText]),
        ], null, null, "Cobrado y gastado son del periodo; saldo y adeudo vencido son de hoy.",
        [
            new PdfChart("Cobrado y gastado por comunidad", Rows.Select(r => r.Data.Name).ToList(),
            [
                new PdfSeries("Cobrado", Rows.Select(r => r.Data.CuotasCents + r.Data.ExtrasCents).ToList(), CommunityStatsViewModel.Azul),
                new PdfSeries("Gastado", Rows.Select(r => r.Data.GastadoCents).ToList(), CommunityStatsViewModel.Ambar),
            ], Format: CommunityStatsViewModel.Pesos),
            new PdfChart("Familias al corriente (%)", Rows.Select(r => r.Data.Name).ToList(),
                [new PdfSeries("%", Rows.Select(r => (long)r.Data.PorcentajeAlCorriente).ToList(), CommunityStatsViewModel.Verde)],
                Horizontal: true, Format: v => $"{v}%"),
            new PdfChart("Adeudo vencido por comunidad (hoy)", Rows.Select(r => r.Data.Name).ToList(),
                [new PdfSeries("Vencido", Rows.Select(r => r.Data.VencidoCents).ToList(), CommunityStatsViewModel.Rojo)],
                Horizontal: true, Format: CommunityStatsViewModel.Pesos),
        ]);
    }
}

/// <summary>Una comunidad en la tabla para comparar.</summary>
public partial class CompareRowViewModel(CommunityComparison data, long max, CommunitiesCompareViewModel owner)
{
    public CommunityComparison Data { get; } = data;

    public string Name => Data.Name;

    public string Municipality => Data.Municipality ?? "";

    public bool IsActive => Data.IsActive;

    public string Familias => Data.Familias.ToString();

    public string Porcentaje => Data.Familias == 0 ? "—" : $"{Data.PorcentajeAlCorriente}%";

    public double PorcentajeWidth => Data.Familias == 0 ? 0 : 70.0 * Data.PorcentajeAlCorriente / 100;

    public bool PorcentajeBajo => Data.Familias > 0 && Data.PorcentajeAlCorriente < 60;

    public string Cobrado => PadronDirectory.Money(Data.CuotasCents + Data.ExtrasCents);

    public string CobradoMes => "Este mes " + PadronDirectory.Money(Data.CobradoMesCents);

    public double CobradoWidth => 90.0 * (Data.CuotasCents + Data.ExtrasCents) / max;

    public string Gastado => PadronDirectory.Money(Data.GastadoCents);

    public string Saldo => PadronDirectory.Money(Data.SaldoCents);

    public bool SaldoNegativo => Data.SaldoCents < 0;

    public string Vencido => PadronDirectory.Money(Data.VencidoCents);

    public bool HasVencido => Data.VencidoCents > 0;

    [RelayCommand]
    private void Open() => owner.Open(this);
}
