using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Sinagua.Core.Auth;
using Sinagua.Core.Entregas;
using Sinagua.Core.Movements;
using Sinagua.Core.Padron;
using Sinagua.Core.Sync;
using Sinagua.Desktop.Services;

namespace Sinagua.Desktop.ViewModels;

public class CorteRowViewModel(CorteRow row)
{
    public CorteRow Row { get; } = row;

    public string Nombre => row.Nombre;

    public string Initials => Initial.Of(row.Nombre);

    /// <summary>Lo que entrega en efectivo o, si gastó más de lo que cobró, lo que hay que reponerle.</summary>
    public string Total => row.ReponerCents > 0 ? $"Reponer {PadronDirectory.Money(row.ReponerCents)}" : PadronDirectory.Money(row.CashCents);

    public string Detalle => (row.Recibos == 1 ? "1 recibo" : $"{row.Recibos} recibos")
        + (row.Gastos switch { 0 => "", 1 => " · 1 gasto", _ => $" · {row.Gastos} gastos" })
        + $" · desde {row.Desde.ToLocalTime():dd/MM/yyyy}";

    /// <summary>"Cobró $300.00 − gastó $50.00 = entrega $250.00".</summary>
    public string Desglose => EntregasViewModel.DesgloseDe(row.CobradoCents, row.GastosCents);
}

public class CorteGastoViewModel(CorteGasto gasto)
{
    public string Concepto => gasto.Concepto;

    public string Fecha => DateOnly.TryParse(gasto.SpentOn, CultureInfo.InvariantCulture, out var d) ? d.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture) : gasto.SpentOn;

    public string Total => $"− {PadronDirectory.Money(gasto.AmountCents)}";

    public bool IsVoided => gasto.IsVoided;
}

public class CorteReciboViewModel(CorteRecibo recibo)
{
    public string Folio => recibo.Folio;

    public string Titular => recibo.Titular;

    public string Fecha => recibo.PaidAt.ToLocalTime().ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture);

    public string Total => PadronDirectory.Money(recibo.TotalCents);

    public bool IsVoided => recibo.IsVoided;
}

public class EntregaRowViewModel(EntregaRow row)
{
    public EntregaRow Row { get; } = row;

    public string Fecha => row.Entrega.ReceivedAt.ToLocalTime().ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture);

    public string Cobrador => row.Cobrador;

    public string Receptor => $"Recibió: {row.Receptor}";

    public string Esperado => PadronDirectory.Money(row.Entrega.CashExpectedCents);

    public string Desglose => EntregasViewModel.DesgloseDe(row.Entrega.CobradoCents, row.Entrega.GastosCents);

    public bool HasGastos => row.Entrega.GastosCents > 0;

    public string Recibido => PadronDirectory.Money(row.Entrega.ReceivedCents);

    public bool Cuadra => row.Entrega.DifferenceCents == 0;

    public bool HasDiferencia => row.Entrega.DifferenceCents != 0 && !IsVoided;

    public string Diferencia => row.Entrega.DifferenceCents switch
    {
        0 => "Completa",
        < 0 => $"Faltaron {PadronDirectory.Money(-row.Entrega.DifferenceCents)}",
        _ => $"Sobraron {PadronDirectory.Money(row.Entrega.DifferenceCents)}",
    };

    public string Nota => row.Entrega.Note ?? "";

    public bool HasNota => !string.IsNullOrEmpty(row.Entrega.Note);

    public bool IsVoided => row.Entrega.IsVoided;

    public string? VoidReason => row.Entrega.VoidReason is { } r ? $"Anulada. Motivo: {r}" : null;

    public bool IsPending => row.State == RowState.Pending;

    public bool IsRejected => row.State == RowState.Rejected;

    public string? Message => row.Message;
}

/// <summary>
/// Entregas y cortes (M10). "Por entregar": lo que cada quien cobró y no ha entregado, menos lo que
/// gastó de ese dinero (su corte, que se imprime); el administrador registra lo que recibe y lo
/// que contó. "Entregas hechas": el historial, con las diferencias. El cobrador solo ve lo suyo.
/// </summary>
public partial class EntregasViewModel : ViewModelBase
{
    private readonly EntregasDirectory _entregas;
    private readonly MovementVoider _voider;
    private readonly UserSession _session;
    private readonly ConnectionStatusViewModel _connection;
    private bool _refreshing;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsPorEntregar), nameof(IsHechas))]
    private bool _showHechas;

    [ObservableProperty]
    private string _resumen = "";

    [ObservableProperty]
    private string? _emptyMessage;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FormTitle), nameof(FormSubtitle), nameof(IsCorte), nameof(IsEntrega), nameof(CanVoid), nameof(Desglose))]
    private CorteRowViewModel? _selectedCorte;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FormTitle), nameof(FormSubtitle), nameof(IsCorte), nameof(IsEntrega), nameof(CanVoid), nameof(Desglose))]
    private EntregaRowViewModel? _selectedEntrega;

    [ObservableProperty]
    private bool _isFormOpen;

    [ObservableProperty]
    private string? _notice;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMessage))]
    private string? _message;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DiferenciaLabel), nameof(HasDiferencia))]
    private string _counted = "";

    [ObservableProperty]
    private string _note = "";

    [ObservableProperty]
    private string _voidReason = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(PreviousPageCommand), nameof(NextPageCommand))]
    private int _page = 1;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(NextPageCommand))]
    private int _totalPages = 1;

    [ObservableProperty]
    private string _pageLabel = "";

    public EntregasViewModel(EntregasDirectory entregas, MovementVoider voider, UserSession session, ConnectionStatusViewModel connection, SyncService sync)
    {
        _entregas = entregas;
        _voider = voider;
        _session = session;
        _connection = connection;
        sync.Completed += (_, _) => Dispatcher.UIThread.Post(() => _ = RefreshAsync());
        _ = RefreshAsync();
    }

    public ObservableCollection<CorteRowViewModel> Cortes { get; } = [];

    public ObservableCollection<EntregaRowViewModel> Entregas { get; } = [];

    /// <summary>Recibos del corte o de la entrega abierta.</summary>
    public ObservableCollection<CorteReciboViewModel> Recibos { get; } = [];

    /// <summary>Gastos del cobrador que se descuentan en el corte o la entrega abierta.</summary>
    public ObservableCollection<CorteGastoViewModel> Gastos { get; } = [];

    [ObservableProperty]
    private bool _hasGastos;

    /// <summary>"Cobró $300.00 − gastó $50.00 = entrega $250.00" del corte o la entrega abierta.</summary>
    public string Desglose => SelectedCorte?.Desglose ?? SelectedEntrega?.Desglose ?? "";

    public static string DesgloseDe(long cobrado, long gastos)
    {
        var neto = cobrado - gastos;
        var final = neto >= 0 ? $"entrega {PadronDirectory.Money(neto)}" : $"hay que reponerle {PadronDirectory.Money(-neto)}";
        return gastos == 0 ? $"Cobró {PadronDirectory.Money(cobrado)}: {final}."
            : $"Cobró {PadronDirectory.Money(cobrado)} − gastó {PadronDirectory.Money(gastos)} = {final}.";
    }

    public bool IsAdmin => _session.Panel == Panels.Admin;

    public bool IsPorEntregar
    {
        get => !ShowHechas;
        set
        {
            if (value) ShowHechas = false;
            else OnPropertyChanged(nameof(IsPorEntregar));
        }
    }

    public bool IsHechas
    {
        get => ShowHechas;
        set
        {
            if (value) ShowHechas = true;
            else OnPropertyChanged(nameof(IsHechas));
        }
    }

    public bool IsCorte => SelectedCorte is not null;

    public bool IsEntrega => SelectedEntrega is not null;

    public bool HasMessage => Message is not null;

    public bool CanVoid => IsAdmin && SelectedEntrega is { IsVoided: false };

    public string FormTitle => SelectedCorte is { } c ? $"Corte de {c.Nombre}"
        : SelectedEntrega is { } e ? $"Entrega de {e.Cobrador}" : "";

    public string? FormSubtitle => SelectedCorte is { } c ? $"{c.Detalle} · {c.Total}"
        : SelectedEntrega?.Fecha;

    /// <summary>"Completa", "Faltan $50.00" o "Sobran $20.00" según lo contado.</summary>
    public string DiferenciaLabel
    {
        get
        {
            if (SelectedCorte is not { } c || Sinagua.Core.Cuotas.CuotasDirectory.ParseMoney(Counted) is not { } cents)
            {
                return "";
            }
            var diff = cents - c.Row.CashCents;
            return diff == 0 ? "Completa: coincide con el corte."
                : diff < 0 ? $"Faltan {PadronDirectory.Money(-diff)}: explique en la nota."
                : $"Sobran {PadronDirectory.Money(diff)}: explique en la nota.";
        }
    }

    public bool HasDiferencia => DiferenciaLabel.Length > 0 && !DiferenciaLabel.StartsWith("Completa", StringComparison.Ordinal);

    partial void OnShowHechasChanged(bool value)
    {
        CloseForm();
        _ = RefreshAsync();
    }

    partial void OnSelectedCorteChanged(CorteRowViewModel? value)
    {
        if (value is null || _refreshing)
        {
            return;
        }

        SelectedEntrega = null;
        Counted = (value.Row.CashCents / 100m).ToString("0.##", CultureInfo.InvariantCulture);
        Note = "";
        Message = null;
        IsFormOpen = true;
        _ = LoadRecibosAsync();
    }

    partial void OnSelectedEntregaChanged(EntregaRowViewModel? value)
    {
        if (value is null || _refreshing)
        {
            return;
        }

        SelectedCorte = null;
        VoidReason = "";
        Message = null;
        IsFormOpen = true;
        _ = LoadRecibosAsync();
    }

    private async Task LoadRecibosAsync()
    {
        var recibos = SelectedCorte is { } c ? await _entregas.CorteAsync(_session, c.Row.CobradorId)
            : SelectedEntrega is { } e ? await _entregas.RecibosDeAsync(_session, e.Row.Entrega)
            : [];
        var gastos = SelectedCorte is { } c2 ? await _entregas.GastosDelCorteAsync(_session, c2.Row.CobradorId)
            : SelectedEntrega is { } e2 ? await _entregas.GastosDeAsync(_session, e2.Row.Entrega)
            : [];
        Recibos.Clear();
        foreach (var r in recibos)
        {
            Recibos.Add(new CorteReciboViewModel(r));
        }
        Gastos.Clear();
        foreach (var g in gastos)
        {
            Gastos.Add(new CorteGastoViewModel(g));
        }
        HasGastos = Gastos.Count > 0;
    }

    public async Task RefreshAsync()
    {
        _refreshing = true;
        var cortes = await _entregas.CortesAsync(_session);
        var corteId = SelectedCorte?.Row.CobradorId;
        Cortes.Clear();
        foreach (var c in cortes)
        {
            Cortes.Add(new CorteRowViewModel(c));
        }
        SelectedCorte = IsFormOpen && corteId is not null ? Cortes.FirstOrDefault(c => c.Row.CobradorId == corteId) : null;

        var page = await _entregas.ListAsync(_session, Page);
        var entregaId = SelectedEntrega?.Row.Entrega.Id;
        Entregas.Clear();
        foreach (var e in page.Rows)
        {
            Entregas.Add(new EntregaRowViewModel(e));
        }
        SelectedEntrega = IsFormOpen && entregaId is not null ? Entregas.FirstOrDefault(e => e.Row.Entrega.Id == entregaId) : null;
        _refreshing = false;
        if (IsFormOpen && SelectedCorte is null && SelectedEntrega is null)
        {
            IsFormOpen = false;
        }

        Page = page.Page;
        TotalPages = page.TotalPages;
        PageLabel = $"Página {page.Page} de {page.TotalPages} · {page.Total} entregas";
        var pendiente = cortes.Sum(c => c.CashCents);
        var reponer = cortes.Sum(c => c.ReponerCents);
        var gastado = cortes.Sum(c => c.GastosCents);
        Resumen = ShowHechas ? ""
            : pendiente == 0 && reponer == 0 ? "No hay dinero por entregar."
            : (pendiente == 0 ? "" : IsAdmin ? $"Por recibir: {PadronDirectory.Money(pendiente)}" : $"Tiene por entregar: {PadronDirectory.Money(pendiente)}")
              + (gastado > 0 && pendiente > 0 ? $" (ya se descontaron {PadronDirectory.Money(gastado)} de gastos)" : "")
              + (reponer == 0 ? "" : (pendiente == 0 ? "" : " · ") + (IsAdmin ? $"Hay que reponer {PadronDirectory.Money(reponer)}" : $"Le deben reponer {PadronDirectory.Money(reponer)}"));
        EmptyMessage = ShowHechas
            ? (page.Total == 0 ? "Todavía no hay entregas." : null)
            : (cortes.Count == 0 ? "Todo el dinero cobrado ya se entregó." : null);
    }

    /// <summary>El administrador registra lo que recibió del corte abierto.</summary>
    [RelayCommand]
    private async Task RecibirAsync()
    {
        if (SelectedCorte is not { } corte)
        {
            return;
        }

        var result = await _entregas.RecibirAsync(_session, corte.Row.CobradorId, Counted, Note);
        if (!result.Success)
        {
            Message = result.Error;
            return;
        }

        var amount = Sinagua.Core.Cuotas.CuotasDirectory.ParseMoney(Counted) ?? 0;
        Message = null;
        IsFormOpen = false;
        SelectedCorte = null;
        Notice = $"Se registró la entrega de {corte.Nombre}: {PadronDirectory.Money(amount)}."
            + (corte.Row.ReponerCents > 0 ? $" Gastó {PadronDirectory.Money(corte.Row.ReponerCents)} más de lo que cobró: hay que reponérselo." : "")
            + (_connection.IsOnline ? "" : " Se enviará cuando haya internet.");
        await RefreshAsync();
        await AfterChangeAsync();
    }

    [RelayCommand]
    private void ImprimirCorte()
    {
        if (SelectedCorte is not { } corte)
        {
            return;
        }

        try
        {
            var tables = new List<PdfTable>
            {
                new("Recibos", ["FOLIO", "FECHA", "TITULAR", "IMPORTE"], [1.2f, 1.6f, 3.2f, 1.2f], [false, false, false, true],
                    Recibos.Select(r => new[] { r.Folio, r.Fecha, r.Titular, r.Total }).ToList(),
                    ["", "", "Cobrado", PadronDirectory.Money(corte.Row.CobradoCents)]),
            };
            if (Gastos.Count > 0)
            {
                tables.Add(new PdfTable("Gastos que pagó con lo cobrado", ["FECHA", "CONCEPTO", "IMPORTE"], [1.6f, 4.4f, 1.2f], [false, false, true],
                    Gastos.Select(g => new[] { g.Fecha, g.Concepto, g.Total }).ToList(),
                    ["", "Gastos", $"− {PadronDirectory.Money(corte.Row.GastosCents)}"]));
            }
            var report = new PdfReport(
                "Corte de cobranza",
                $"{corte.Nombre} · {DateTime.Now:dd/MM/yyyy}",
                [("Recibos por entregar", corte.Row.Recibos.ToString(CultureInfo.InvariantCulture)),
                 ("Cobrado", PadronDirectory.Money(corte.Row.CobradoCents)),
                 ("Gastos del cobrador", PadronDirectory.Money(corte.Row.GastosCents)),
                 (corte.Row.ReponerCents > 0 ? "Hay que reponerle" : "Total a entregar", PadronDirectory.Money(corte.Row.ReponerCents > 0 ? corte.Row.ReponerCents : corte.Row.CashCents))],
                tables,
                [$"Entrega: {corte.Nombre}", "Recibe"],
                _session.CommunityName);
            ReportPdf.OpenTemp(report, $"Corte {corte.Nombre} {DateTime.Now:yyyy-MM-dd}.pdf");
        }
        catch (Exception ex)
        {
            Message = $"No se pudo abrir el corte: {ex.Message}";
        }
    }

    [RelayCommand]
    private async Task VoidAsync()
    {
        if (SelectedEntrega is not { } entrega)
        {
            return;
        }

        var result = await _voider.VoidAsync<LocalEntrega>(_session, entrega.Row.Entrega.Id, VoidReason);
        if (!result.Success)
        {
            Message = result.Error;
            return;
        }

        Message = null;
        IsFormOpen = false;
        SelectedEntrega = null;
        Notice = $"Se anuló la entrega de {entrega.Cobrador}; sus recibos y gastos vuelven a quedar por entregar."
            + (_connection.IsOnline ? "" : " Se enviará cuando haya internet.");
        await RefreshAsync();
        await AfterChangeAsync();
    }

    private async Task AfterChangeAsync()
    {
        await _connection.RefreshPendingAsync();
        if (_connection.IsOnline)
        {
            _ = _connection.SyncNowCommand.ExecuteAsync(null);
        }
    }

    [RelayCommand]
    private void CloseForm()
    {
        IsFormOpen = false;
        SelectedCorte = null;
        SelectedEntrega = null;
        Message = null;
    }

    private bool CanGoBack() => Page > 1;

    [RelayCommand(CanExecute = nameof(CanGoBack))]
    private async Task PreviousPageAsync()
    {
        Page--;
        await RefreshAsync();
    }

    private bool CanGoForward() => Page < TotalPages;

    [RelayCommand(CanExecute = nameof(CanGoForward))]
    private async Task NextPageAsync()
    {
        Page++;
        await RefreshAsync();
    }
}
