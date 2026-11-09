using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Sinagua.Core.Auth;
using Sinagua.Core.Cobranza;
using Sinagua.Core.Cuotas;
using Sinagua.Core.Movements;
using Sinagua.Core.Padron;
using Sinagua.Core.Sync;

namespace Sinagua.Desktop.ViewModels;

/// <summary>
/// Cobranza (M7): buscar el domicilio, elegir la familia, marcar en la cuadrícula los meses y
/// multas que paga (cada uno completo, sin pagos parciales) y entregar el recibo con folio.
/// La pestaña Recibos lista lo cobrado; el administrador puede anular un recibo con motivo.
/// </summary>
public partial class CobranzaViewModel : ViewModelBase
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Current), nameof(IsCobrar), nameof(IsRecibos))]
    private bool _showRecibos;

    public CobranzaViewModel(CobranzaDirectory cobranza, MovementVoider voider, UserSession session, ConnectionStatusViewModel connection, SyncService sync,
        Sinagua.Core.Comunidad.AjustesDirectory? ajustes = null)
    {
        Cobrar = new CobrarViewModel(this, cobranza, session, connection, ajustes);
        Recibos = new RecibosViewModel(this, cobranza, voider, session, connection);
        sync.Completed += (_, _) => Dispatcher.UIThread.Post(() => _ = RefreshAsync());
        _ = RefreshAsync();
    }

    public CobrarViewModel Cobrar { get; }

    public RecibosViewModel Recibos { get; }

    public ViewModelBase Current => ShowRecibos ? Recibos : Cobrar;

    public bool IsCobrar
    {
        get => !ShowRecibos;
        set
        {
            if (value) ShowRecibos = false;
            else OnPropertyChanged(nameof(IsCobrar));
        }
    }

    public bool IsRecibos
    {
        get => ShowRecibos;
        set
        {
            if (value) ShowRecibos = true;
            else OnPropertyChanged(nameof(IsRecibos));
        }
    }

    public async Task RefreshAsync()
    {
        await Cobrar.RefreshAsync();
        await Recibos.RefreshAsync();
    }

    internal static string Phone(string? phone) => phone is { Length: 10 } p ? $"{p[..3]} {p[3..6]} {p[6..]}" : "";
}

/// <summary>Un recibo para mostrar (después de cobrar o desde la lista).</summary>
public class ReciboViewModel(Recibo recibo, string? community = null)
{
    public Recibo Recibo { get; } = recibo;

    /// <summary>Nombre de la comunidad para el encabezado del PDF.</summary>
    public string? Community { get; } = community;

    public string TotalWords => $"({NumberWords.Pesos(recibo.TotalCents)})";

    public string Folio => recibo.Folio;

    public string Fecha => recibo.PaidAt.ToLocalTime().ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture);

    public string Familia => recibo.Familia;

    /// <summary>Quien pagó (el titular), o el nombre de la familia si no tiene titular.</summary>
    public string Pagador => recibo.Titular ?? recibo.Familia;

    public string? Cobradores => recibo.Cobradores is { Length: > 0 } c ? $"Cobradores: {c}" : null;

    public bool HasCobradores => recibo.Cobradores is { Length: > 0 };
    public string Domicilio => recibo.Domicilio;

    public string? Paquete => recibo.Paquete;

    public bool HasPaquete => recibo.Paquete is not null;

    public string Titular => recibo.Titular is { } t ? $"Titular: {t}" : "Sin titular";

    public string Cobrador => recibo.Cobrador is { } c ? $"Cobró: {c}" : "";

    public IReadOnlyList<ReciboLineViewModel> Lines { get; } = recibo.Lines.Select(l => new ReciboLineViewModel(l)).ToList();

    public string Total => PadronDirectory.Money(recibo.TotalCents);

    public bool IsVoided => recibo.IsVoided;

    public string? VoidReason => recibo.VoidReason is { } r ? $"Recibo anulado. Motivo: {r}" : null;

    public bool IsPending => recibo.State == RowState.Pending;

    public bool IsRejected => recibo.State == RowState.Rejected;

    public string? Message => recibo.Message;
}

public class ReciboLineViewModel(ReciboLine line)
{
    public string Concept => line.Concept;

    public string Amount => PadronDirectory.Money(line.AmountCents);
}

// ---- Cobrar --------------------------------------------------------------------------------

public class CobroRowViewModel(CobroRow row)
{
    public CobroRow Row { get; } = row;

    public string Domicilio => row.Vivienda.Label;

    public string? Referencia => row.Vivienda.Reference;

    public bool HasReferencia => !string.IsNullOrEmpty(row.Vivienda.Reference);

    public string Familia => row.Familia.Name;

    /// <summary>Quien paga el agua; si la familia no tiene titular, su nombre.</summary>
    public string Titular => row.Familia.HeadName ?? row.Familia.Name;

    public string Initials => Initial.Of(Titular);

    public string Phone => CobranzaViewModel.Phone(row.Familia.HeadPhone);

    /// <summary>"También: López Ruiz" (otros titulares de la casa; la cuota es una para toda la casa).</summary>
    public string? Comparten => row.Comparten is { } c ? $"Paga por toda la casa · también: {c}" : null;

    public bool HasComparten => row.Comparten is not null;

    /// <summary>"Encontrado por: Rosa Peña" (otro titular de la casa).</summary>
    public string? Coincide => row.Coincide is { } c ? $"Encontrado por: {c}" : null;

    public bool HasCoincide => row.Coincide is not null;

    public bool HasDebt => row.Familia.OwedCents > 0;

    public string Adeudo => HasDebt ? $"Debe {PadronDirectory.Money(row.Familia.OwedCents)}" : "Al corriente";

    /// <summary>"2 periodos y 1 multa · desde Oct 2026".</summary>
    public string Detalle
    {
        get
        {
            var f = row.Familia;
            var periodos = f.PendingCount - f.Multas;
            var partes = new List<string>();
            if (periodos > 0) partes.Add(periodos == 1 ? "1 periodo" : $"{periodos} periodos");
            if (f.Multas > 0) partes.Add(f.Multas == 1 ? "1 multa" : $"{f.Multas} multas");
            return HasDebt ? $"{string.Join(" y ", partes)} · desde {f.Desde}" : "";
        }
    }
}

/// <summary>
/// Una celda de la cuadrícula: un mes con sus multas en el mismo recuadro (o una multa suelta si su
/// mes ya se pagó). Se marca entera (sin pagos parciales): al marcar el mes se paga también su multa.
/// </summary>
public partial class CellViewModel(CargoCell cell, IReadOnlyList<CargoCell>? multas = null) : ObservableObject
{
    private readonly IReadOnlyList<CargoCell> _multas = multas ?? [];

    [ObservableProperty]
    private bool _isChecked;

    public Guid Id => cell.Cargo.Id;

    /// <summary>Lo que se paga al marcarla: el mes y sus multas.</summary>
    public IEnumerable<Guid> Ids => _multas.Select(m => m.Cargo.Id).Prepend(cell.Cargo.Id);

    public long Cents => cell.Cargo.AmountCents + MultaCents;

    private long MultaCents => _multas.Sum(m => m.Cargo.AmountCents);

    public string Title => cell.ShortLabel;

    public string Detail => cell.Cargo.IsMulta
        ? cell.Cargo.Description ?? "Multa"
        : HasMulta
            ? $"Cuota {PadronDirectory.Money(cell.Cargo.AmountCents)} + multa {PadronDirectory.Money(MultaCents)}"
              + (string.Join(", ", _multas.Select(m => m.Cargo.Description).OfType<string>()) is { Length: > 0 } motivo ? $" ({motivo})" : "")
            : "Cuota";

    public string Amount => PadronDirectory.Money(Cents);

    /// <summary>El mes trae multa: "+ multa $50.00".</summary>
    public bool HasMulta => _multas.Count > 0;

    public string MultaLabel => $"+ multa {PadronDirectory.Money(MultaCents)}";

    /// <summary>Una multa sola o un mes con multa: se pinta como multa.</summary>
    public bool IsMulta => cell.Cargo.IsMulta || HasMulta;

    public bool CanPay => cell.Status == CellStatus.PorPagar;

    public bool IsPaid => cell.Status == CellStatus.Pagado;

    /// <summary>Mes que todavía no vence: se paga por adelantado.</summary>
    public bool IsAdvance => cell.IsAdvance;

    public string Status => cell.IsAdvance ? "Adelantar" : cell.Status switch
    {
        CellStatus.Pagado => $"Pagado · {cell.Folio}",
        CellStatus.Anulado => "Anulado",
        _ => "Por pagar",
    };

    /// <summary>
    /// Junta cada multa con el mes al que pertenece cuando están igual (las dos por pagar, o pagadas
    /// en el mismo recibo); si no, la multa queda en su propio recuadro.
    /// </summary>
    public static List<CellViewModel> Group(IEnumerable<CargoCell> cells)
    {
        var list = cells.Where(c => c.Status != CellStatus.Anulado).ToList();
        var months = list.Where(c => !c.Cargo.IsMulta && !c.IsAdvance).ToList();
        var byMonth = months.ToDictionary(c => c, _ => new List<CargoCell>());
        var sueltas = new HashSet<CargoCell>();
        foreach (var multa in list.Where(c => c.Cargo.IsMulta))
        {
            var mes = months.FirstOrDefault(m => Covers(m.Cargo, multa.Cargo) && m.Status == multa.Status && m.Folio == multa.Folio);
            if (mes is null)
            {
                sueltas.Add(multa);
            }
            else
            {
                byMonth[mes].Add(multa);
            }
        }

        return list
            .Where(c => !c.Cargo.IsMulta || sueltas.Contains(c))
            .Select(c => new CellViewModel(c, byMonth.GetValueOrDefault(c)))
            .ToList();
    }

    /// <summary>El periodo de la cuota (uno o varios meses) incluye el mes de la multa.</summary>
    private static bool Covers(LocalCargo cuota, LocalCargo multa)
    {
        var start = cuota.Year * 12 + cuota.Month;
        var month = multa.Year * 12 + multa.Month;
        return month >= start && month < start + Math.Max(1, cuota.Meses);
    }
}

public partial class CobrarViewModel : ViewModelBase
{
    private readonly CobranzaDirectory _cobranza;
    private readonly UserSession _session;
    private readonly ConnectionStatusViewModel _connection;
    private bool _refreshing;

    [ObservableProperty]
    private string _search = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(PreviousPageCommand), nameof(NextPageCommand))]
    private int _page = 1;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(NextPageCommand))]
    private int _totalPages = 1;

    [ObservableProperty]
    private string _pageLabel = "";

    [ObservableProperty]
    private string? _emptyMessage;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsTodos), nameof(IsDeben), nameof(IsAlCorriente))]
    private CobroFiltro _filtro;

    /// <summary>"3 de 5 titulares deben · $900.00 por cobrar".</summary>
    [ObservableProperty]
    private string _resumen = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FormTitle), nameof(FormSubtitle))]
    private CobroRowViewModel? _selected;

    [ObservableProperty]
    private bool _isFormOpen;

    [ObservableProperty]
    private string? _notice;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMessage))]
    private string? _message;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TotalLabel), nameof(PayLabel))]
    [NotifyCanExecuteChangedFor(nameof(PayCommand))]
    private long _selectedCents;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsReceipt), nameof(IsGrid), nameof(FormTitle), nameof(FormSubtitle))]
    private ReciboViewModel? _recibo;

    private readonly Sinagua.Core.Comunidad.AjustesDirectory? _ajustes;

    /// <summary>"Multa de $50 por cada mes no pagado… Se pueden pagar hasta 3 meses por adelantado."</summary>
    [ObservableProperty]
    private string? _ajustesNote;

    public CobrarViewModel(CobranzaViewModel owner, CobranzaDirectory cobranza, UserSession session, ConnectionStatusViewModel connection,
        Sinagua.Core.Comunidad.AjustesDirectory? ajustes = null)
    {
        _ajustes = ajustes;
        Owner = owner;
        _cobranza = cobranza;
        _session = session;
        _connection = connection;
    }

    public CobranzaViewModel Owner { get; }

    public ObservableCollection<CobroRowViewModel> Rows { get; } = [];

    public ObservableCollection<CellViewModel> Cells { get; } = [];

    public bool IsReceipt => Recibo is not null;

    public bool IsGrid => Recibo is null;

    public bool HasMessage => Message is not null;

    public bool HasPending => Cells.Any(c => c.CanPay);

    public string FormTitle => Recibo is not null ? $"Recibo {Recibo.Folio}" : Selected is null ? "Cobrar" : $"Cobrar a {Selected.Titular}";

    public string FormSubtitle => Recibo is not null ? "Entregue el recibo al titular." : Selected is null ? "" : Selected.Domicilio;

    public string TotalLabel => PadronDirectory.Money(SelectedCents);

    public string PayLabel => SelectedCents == 0 ? "Marque lo que paga" : $"Cobrar {PadronDirectory.Money(SelectedCents)}";

    public string SearchHint => "Buscar titular o domicilio";

    public bool IsTodos
    {
        get => Filtro == CobroFiltro.Todos;
        set => SetFiltro(value, CobroFiltro.Todos);
    }

    public bool IsDeben
    {
        get => Filtro == CobroFiltro.Deben;
        set => SetFiltro(value, CobroFiltro.Deben);
    }

    public bool IsAlCorriente
    {
        get => Filtro == CobroFiltro.AlCorriente;
        set => SetFiltro(value, CobroFiltro.AlCorriente);
    }

    private void SetFiltro(bool on, CobroFiltro filtro)
    {
        if (on)
        {
            Filtro = filtro;
            return;
        }

        // Un botón del filtro no se apaga solo: siempre queda uno marcado.
        OnPropertyChanged(nameof(IsTodos));
        OnPropertyChanged(nameof(IsDeben));
        OnPropertyChanged(nameof(IsAlCorriente));
    }

    partial void OnSearchChanged(string value)
    {
        Page = 1;
        _ = RefreshAsync();
    }

    partial void OnFiltroChanged(CobroFiltro value)
    {
        Page = 1;
        _ = RefreshAsync();
    }

    partial void OnSelectedChanged(CobroRowViewModel? value)
    {
        if (value is null || _refreshing)
        {
            return;
        }

        Recibo = null;
        Message = null;
        IsFormOpen = true;
        _ = LoadCellsAsync();
    }

    public async Task RefreshAsync()
    {
        var page = await _cobranza.SearchAsync(_session, Search, Page, Filtro);
        var selectedId = Selected?.Row.Familia.Id;
        _refreshing = true;
        Rows.Clear();
        foreach (var row in page.Rows)
        {
            Rows.Add(new CobroRowViewModel(row));
        }
        Selected = IsFormOpen && selectedId is not null ? Rows.FirstOrDefault(r => r.Row.Familia.Id == selectedId) ?? Selected : Selected;
        _refreshing = false;
        Page = page.Page;
        TotalPages = page.TotalPages;
        PageLabel = $"Página {page.Page} de {page.TotalPages} · {page.Total} titulares";
        var r = await _cobranza.ResumenAsync(_session);
        Resumen = r.ConAdeudo == 0 ? "Todos están al corriente" : $"{r.ConAdeudo} de {r.Titulares} deben · {PadronDirectory.Money(r.PorCobrarCents)} por cobrar";
        if (_ajustes is not null)
        {
            var a = await _ajustes.GetAsync();
            AjustesNote = $"{Sinagua.Core.Comunidad.AjustesDirectory.Today(a, DateTime.Today).Text} {Sinagua.Core.Comunidad.AjustesDirectory.Describe(a)}";
        }
        EmptyMessage = page.Total > 0 ? null
            : !string.IsNullOrWhiteSpace(Search) ? "No hay titulares que coincidan con la búsqueda."
            : Filtro == CobroFiltro.Deben ? "Nadie debe. Todos los titulares están al corriente."
            : Filtro == CobroFiltro.AlCorriente ? "Ningún titular está al corriente todavía."
            : "Todavía no hay titulares. Pulse Sincronizar para descargarlos.";
    }

    private async Task LoadCellsAsync()
    {
        foreach (var cell in Cells)
        {
            cell.PropertyChanged -= OnCellChanged;
        }
        Cells.Clear();
        if (Selected is { } row)
        {
            foreach (var vm in CellViewModel.Group(await _cobranza.CellsAsync(_session, row.Row.Familia.Id)))
            {
                vm.PropertyChanged += OnCellChanged;
                Cells.Add(vm);
            }
        }
        SelectedCents = 0;
        OnPropertyChanged(nameof(HasPending));
    }

    private void OnCellChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(CellViewModel.IsChecked))
        {
            SelectedCents = Cells.Where(c => c.IsChecked).Sum(c => c.Cents);
        }
    }

    /// <summary>Abre la cuadrícula de un titular (desde Inicio).</summary>
    public async Task OpenFamiliaAsync(Guid familiaId)
    {
        if (await _cobranza.RowAsync(_session, familiaId) is { } row)
        {
            Selected = new CobroRowViewModel(row);
        }
    }

    /// <summary>Marca todo lo pendiente (o lo desmarca si ya estaba todo marcado).</summary>
    [RelayCommand]
    private void ToggleAll()
    {
        // Lo vencido y el mes actual; los meses por adelantado se marcan uno por uno.
        var pending = Cells.Where(c => c.CanPay && !c.IsAdvance).ToList();
        var mark = pending.Any(c => !c.IsChecked);
        foreach (var cell in pending)
        {
            cell.IsChecked = mark;
        }
    }

    private bool CanPay() => SelectedCents > 0;

    [RelayCommand(CanExecute = nameof(CanPay))]
    private async Task PayAsync()
    {
        if (Selected is not { } row)
        {
            return;
        }

        var result = await _cobranza.PayAsync(_session, row.Row.Familia.Id, [.. Cells.Where(c => c.IsChecked).SelectMany(c => c.Ids)]);
        if (!result.Success)
        {
            Message = result.Error;
            FormAlertViewModel.Current.ShowError(result.Error);
            return;
        }

        Message = null;
        Recibo = new ReciboViewModel(result.Recibo!, _session.CommunityName);
        Notice = _connection.IsOnline
            ? $"Cobro registrado con el folio {Recibo.Folio}."
            : $"Cobro registrado con el folio {Recibo.Folio}. Se enviará cuando haya internet.";
        await Owner.RefreshAsync();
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
        Selected = null;
        Recibo = null;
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

// ---- Recibos -------------------------------------------------------------------------------

public partial class RecibosViewModel : ViewModelBase
{
    private readonly CobranzaDirectory _cobranza;
    private readonly MovementVoider _voider;
    private readonly UserSession _session;
    private readonly ConnectionStatusViewModel _connection;
    private bool _refreshing;

    [ObservableProperty]
    private string _search = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(PreviousPageCommand), nameof(NextPageCommand))]
    private int _page = 1;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(NextPageCommand))]
    private int _totalPages = 1;

    [ObservableProperty]
    private string _pageLabel = "";

    [ObservableProperty]
    private string? _emptyMessage;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanVoid))]
    private ReciboViewModel? _selected;

    [ObservableProperty]
    private bool _isFormOpen;

    [ObservableProperty]
    private string? _notice;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMessage))]
    private string? _message;

    [ObservableProperty]
    private string _voidReason = "";

    public RecibosViewModel(CobranzaViewModel owner, CobranzaDirectory cobranza, MovementVoider voider, UserSession session, ConnectionStatusViewModel connection)
    {
        Owner = owner;
        _cobranza = cobranza;
        _voider = voider;
        _session = session;
        _connection = connection;
    }

    public CobranzaViewModel Owner { get; }

    public ObservableCollection<ReciboViewModel> Rows { get; } = [];

    public bool HasMessage => Message is not null;

    /// <summary>Solo el administrador anula recibos.</summary>
    public bool CanVoid => _session.Panel == Panels.Admin && Selected is { IsVoided: false };

    partial void OnSearchChanged(string value)
    {
        Page = 1;
        _ = RefreshAsync();
    }

    partial void OnSelectedChanged(ReciboViewModel? value)
    {
        if (value is null || _refreshing)
        {
            return;
        }

        VoidReason = "";
        Message = null;
        IsFormOpen = true;
    }

    public async Task RefreshAsync()
    {
        var page = await _cobranza.ListRecibosAsync(_session, Search, Page);
        var selectedId = Selected?.Recibo.PagoId;
        _refreshing = true;
        Rows.Clear();
        foreach (var recibo in page.Rows)
        {
            Rows.Add(new ReciboViewModel(recibo, _session.CommunityName));
        }
        Selected = IsFormOpen && selectedId is not null ? Rows.FirstOrDefault(r => r.Recibo.PagoId == selectedId) : null;
        _refreshing = false;
        Page = page.Page;
        TotalPages = page.TotalPages;
        PageLabel = $"Página {page.Page} de {page.TotalPages} · {page.Total} recibos";
        EmptyMessage = page.Total > 0 ? null : string.IsNullOrWhiteSpace(Search) ? "Todavía no hay cobros." : "No hay recibos que coincidan con la búsqueda.";
    }

    [RelayCommand]
    private async Task VoidAsync()
    {
        if (Selected is not { } recibo)
        {
            return;
        }

        var result = await _voider.VoidAsync<LocalPago>(_session, recibo.Recibo.PagoId, VoidReason);
        if (!result.Success)
        {
            Message = result.Error;
            return;
        }

        Message = null;
        Notice = $"Se anuló el recibo {recibo.Folio}; sus meses y multas vuelven a quedar por pagar."
            + (_connection.IsOnline ? "" : " Se enviará cuando haya internet.");
        await Owner.RefreshAsync();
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
        Selected = null;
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
