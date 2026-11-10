using System;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Sinagua.Core.Api;
using Sinagua.Core.Auth;
using Sinagua.Core.Gastos;
using Sinagua.Core.Movements;
using Sinagua.Core.Padron;
using Sinagua.Core.Sync;
using Sinagua.Desktop.Services;

namespace Sinagua.Desktop.ViewModels;

/// <summary>
/// Un fondo con su saldo en la lista desplegable; el primero es "Todos los fondos". Se actualiza en
/// su lugar (<see cref="Update"/>) para que la lista no pierda lo que está elegido.
/// </summary>
public class FondoCardViewModel(FondoRow? row, long saldoTotal = 0) : CommunityToolkit.Mvvm.ComponentModel.ObservableObject
{
    private long saldoTotal = saldoTotal;

    public FondoRow? Row { get; private set; } = row;

    public void Update(FondoRow? newRow, long newTotal)
    {
        Row = newRow;
        saldoTotal = newTotal;
        OnPropertyChanged(string.Empty);
    }

    public bool IsAll => Row is null;

    public FondoFilter Filter => Row is null ? FondoFilter.Todos : FondoFilter.De(Row.Id);

    public string Name => Row?.Name ?? "Todos los fondos";

    public string Saldo => PadronDirectory.Money(Row?.SaldoCents ?? saldoTotal);

    public bool IsNegative => (Row?.SaldoCents ?? saldoTotal) < 0;

    public string Detalle => Row is null ? "Saldo total"
        : $"Entró {PadronDirectory.Money(Row.EntradasCents)} · salió {PadronDirectory.Money(Row.SalidasCents)}";
}

/// <summary>Fondo para elegir al registrar un gasto: "Baños comunitarios · hay $305.00".</summary>
public record FondoOption(Guid? Id, string Name, long SaldoCents)
{
    public string Label => $"{Name} · hay {PadronDirectory.Money(SaldoCents)}";

    public override string ToString() => Label;
}

public class GastoRowViewModel(GastoRow row)
{
    public GastoRow Row { get; } = row;

    public string Fecha => GastosDirectory.DateLabel(row.Gasto.SpentOn);

    public string Concepto => row.Gasto.Concepto;

    public string Fondo => row.Fondo;

    public string Nota => row.Gasto.Note ?? "";

    public bool HasNota => !string.IsNullOrEmpty(row.Gasto.Note);

    public string Registro => row.RecordedByName is { } name ? $"Registró: {name}" : "";

    public string Monto => PadronDirectory.Money(row.Gasto.AmountCents);

    public bool IsVoided => row.Gasto.IsVoided;

    public string? VoidReason => row.Gasto.VoidReason is { } r ? $"Anulado. Motivo: {r}" : null;

    public bool HasComprobante => row.Gasto.TieneComprobante;

    public bool SinComprobante => !row.Gasto.TieneComprobante && !row.Gasto.IsVoided;

    public string ComprobanteLabel => row.Gasto.ComprobantePending ? "Comprobante por subir" : row.Gasto.TieneComprobante ? "Con comprobante" : "Sin comprobante";

    public bool IsPending => row.State == RowState.Pending;

    public bool IsRejected => row.State == RowState.Rejected;

    public string? Message => row.Message;
}

/// <summary>
/// Gastos (M9): arriba los fondos con su saldo (clic = ver solo sus gastos); el "+" registra un
/// gasto eligiendo de qué fondo sale, con su comprobante (foto o PDF). Si está mal, se anula con
/// motivo y el dinero vuelve a su fondo.
/// </summary>
public partial class GastosViewModel : ViewModelBase
{
    /// <summary>La pantalla Dinero que la contiene (pone las pestañas Entradas / Salidas), si la hay.</summary>
    public DineroViewModel? Owner { get; set; }

    private readonly GastosDirectory _gastos;
    private readonly MovementVoider _voider;
    private readonly UserSession _session;
    private readonly ConnectionStatusViewModel _connection;
    private readonly ISinaguaApi? _api;
    private bool _refreshing;

    [ObservableProperty]
    private FondoCardViewModel? _selectedFondo;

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
    private string _resumen = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsNuevo), nameof(IsDetalle), nameof(FormTitle), nameof(FormSubtitle), nameof(CanVoid))]
    private bool _isFormOpen;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsNuevo), nameof(IsDetalle), nameof(FormTitle), nameof(FormSubtitle), nameof(CanVoid), nameof(CanAttach))]
    private GastoRowViewModel? _selected;

    [ObservableProperty]
    private string? _notice;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMessage))]
    private string? _message;

    [ObservableProperty]
    private FondoOption? _formFondo;

    [ObservableProperty]
    private string _formConcepto = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NeedsAuthorization), nameof(AuthorizationHint))]
    private string _formAmount = "";

    /// <summary>Código del administrador para una salida del cobrador que pasa el tope.</summary>
    [ObservableProperty]
    private string _formCodigo = "";

    /// <summary>Tope de salidas del cobrador (de los ajustes de la comunidad).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NeedsAuthorization), nameof(AuthorizationHint))]
    private long? _tope;

    [ObservableProperty]
    private DateOnly? _formDate;

    [ObservableProperty]
    private string _formNote = "";

    /// <summary>Foto o PDF elegido para el gasto nuevo.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ComprobanteName), nameof(HasFormComprobante))]
    private string? _formComprobante;

    [ObservableProperty]
    private string _voidReason = "";

    public GastosViewModel(GastosDirectory gastos, MovementVoider voider, UserSession session, ConnectionStatusViewModel connection, SyncService sync,
        ISinaguaApi? api = null)
    {
        _gastos = gastos;
        _voider = voider;
        _session = session;
        _connection = connection;
        _api = api;
        sync.Completed += (_, _) => Dispatcher.UIThread.Post(() => _ = RefreshAsync());
        _ = RefreshAsync();
    }

    public ObservableCollection<FondoCardViewModel> Fondos { get; } = [];

    public ObservableCollection<FondoOption> FondoOptions { get; } = [];

    public ObservableCollection<GastoRowViewModel> Rows { get; } = [];

    public bool IsNuevo => IsFormOpen && Selected is null;

    public bool IsDetalle => IsFormOpen && Selected is not null;

    public bool HasMessage => Message is not null;

    public bool CanVoid => IsDetalle && Selected is { IsVoided: false } && _session.Panel == Panels.Admin;

    public bool CanAttach => Selected is { IsVoided: false };

    public bool HasFormComprobante => FormComprobante is not null;

    /// <summary>Solo el administrador anula salidas.</summary>
    public bool IsAdmin => _session.Panel == Panels.Admin;

    public bool NeedsAuthorization => GastosDirectory.NeedsAuthorization(_session,
        Tope, Sinagua.Core.Cuotas.CuotasDirectory.ParseMoney(FormAmount) ?? 0);

    public string AuthorizationHint => Tope is { } t
        ? $"Pasa del tope de {PadronDirectory.Money(t)}. Pida al administrador un código (se lo dicta o se lo manda por WhatsApp). Se necesita internet."
        : "";

    public string ComprobanteName => FormComprobante is { } path ? Path.GetFileName(path) : "Sin comprobante";

    public string FormTitle => Selected is { } s ? s.Concepto : "Registrar gasto";

    public string? FormSubtitle => Selected is { } s ? $"{s.Fondo} · {s.Fecha}" : "Dinero que sale de un fondo de la comunidad.";

    partial void OnSelectedFondoChanged(FondoCardViewModel? value)
    {
        if (_refreshing)
        {
            return;
        }

        Page = 1;
        _ = RefreshAsync();
    }

    partial void OnSearchChanged(string value)
    {
        Page = 1;
        _ = RefreshAsync();
    }

    partial void OnSelectedChanged(GastoRowViewModel? value)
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
        Tope = await _gastos.TopeEgresoAsync();
        var fondos = await _gastos.FondosAsync(_session);
        var filter = SelectedFondo?.Filter;

        _refreshing = true;
        long total = fondos.Sum(f => f.SaldoCents);
        if (Fondos.Select(f => f.Filter).SequenceEqual(fondos.Select(f => FondoFilter.De(f.Id)).Prepend(FondoFilter.Todos)))
        {
            // Mismos fondos: se actualizan en su lugar y la lista sigue mostrando el elegido.
            Fondos[0].Update(null, total);
            for (var i = 0; i < fondos.Count; i++)
            {
                Fondos[i + 1].Update(fondos[i], 0);
            }
        }
        else
        {
            SelectedFondo = null;
            Fondos.Clear();
            Fondos.Add(new FondoCardViewModel(null, total));
            foreach (var f in fondos)
            {
                Fondos.Add(new FondoCardViewModel(f));
            }
        }
        SelectedFondo = Fondos.FirstOrDefault(f => f.Filter == filter) ?? Fondos[0];

        var chosen = FormFondo?.Id;
        FondoOptions.Clear();
        foreach (var f in fondos.Where(f => f.IsActive))
        {
            FondoOptions.Add(new FondoOption(f.Id, f.Name, f.SaldoCents));
        }
        FormFondo = FormFondo is null ? null : FondoOptions.FirstOrDefault(o => o.Id == chosen);
        _refreshing = false;

        var page = await _gastos.ListAsync(_session, SelectedFondo?.Filter, Search, Page);
        var selectedId = Selected?.Row.Gasto.Id;
        _refreshing = true;
        Rows.Clear();
        foreach (var row in page.Rows)
        {
            Rows.Add(new GastoRowViewModel(row));
        }
        Selected = IsFormOpen && selectedId is not null ? Rows.FirstOrDefault(r => r.Row.Gasto.Id == selectedId) : null;
        _refreshing = false;

        Page = page.Page;
        TotalPages = page.TotalPages;
        PageLabel = $"Página {page.Page} de {page.TotalPages} · {page.Total} gastos";
        Resumen = page.Total == 0 ? "" : $"Gastado: {PadronDirectory.Money(page.TotalCents)}";
        EmptyMessage = page.Total > 0 ? null
            : !string.IsNullOrWhiteSpace(Search) ? "No hay gastos que coincidan con la búsqueda."
            : "Todavía no hay gastos. Pulse + para registrar uno.";
    }

    [RelayCommand]
    private void NewGasto()
    {
        Selected = null;
        Message = null;
        FormFondo = SelectedFondo is { IsAll: false, Row: { } row }
            ? FondoOptions.FirstOrDefault(o => o.Id == row.Id)
            : FondoOptions.FirstOrDefault();
        FormConcepto = "";
        FormAmount = "";
        FormCodigo = "";
        FormDate = _gastos.Today;
        FormNote = "";
        FormComprobante = null;
        IsFormOpen = true;
        OnPropertyChanged(nameof(IsNuevo));
    }

    /// <summary>El archivo que se eligió en la ventana de archivos (foto o PDF).</summary>
    public async Task UseComprobanteAsync(string path)
    {
        // Las fotos se reducen antes de guardarlas para que siempre se puedan subir.
        path = Services.PhotoShrinker.Shrink(path);
        if (ComprobanteStore.Validate(path) is { } error)
        {
            Message = error;
            return;
        }

        Message = null;
        if (Selected is { } row)
        {
            var result = await _gastos.AttachComprobanteAsync(_session, row.Row.Gasto.Id, path);
            if (!result.Success)
            {
                Message = result.Error;
                return;
            }

            Notice = _connection.IsOnline ? "Comprobante guardado; se está subiendo." : "Comprobante guardado; se subirá cuando haya internet.";
            await RefreshAsync();
            await AfterChangeAsync();
            return;
        }

        FormComprobante = path;
    }

    [RelayCommand]
    private void QuitarComprobante() => FormComprobante = null;

    [RelayCommand]
    private async Task VerComprobanteAsync()
    {
        if (Selected is not { } row)
        {
            return;
        }

        try
        {
            var path = _api is null
                ? row.Row.Gasto.ComprobantePath
                : await _gastos.ComprobanteFileAsync(_api, row.Row.Gasto.Id);
            if (path is null)
            {
                Message = "Este gasto no tiene comprobante.";
                return;
            }
            FileOpener.Open(path);
        }
        catch (Exception ex) when (ex is ApiException or System.Net.Http.HttpRequestException or TaskCanceledException)
        {
            Message = "El comprobante está en el servidor; conéctese a internet para verlo.";
        }
    }

    [RelayCommand]
    private async Task SaveAsync()
    {
        var check = FormCheck.New()
            .When(FormFondo is null, "FormFondo", "Elija de qué fondo sale el gasto.")
            .Text(FormConcepto, "FormConcepto", "Escriba en qué se gastó.")
            .Money(FormAmount, "FormAmount", "Escriba el monto")
            .When(FormDate is null, "FormDate", "Elija la fecha del gasto.");
        if (check.Warn())
        {
            Message = check.First;
            return;
        }

        // Salida del cobrador que pasa el tope: primero se canjea el código del administrador.
        Guid? gastoId = null;
        Guid? autorizacionId = null;
        string? autorizadoPor = null;
        var cents = Sinagua.Core.Cuotas.CuotasDirectory.ParseMoney(FormAmount) ?? 0;
        if (NeedsAuthorization)
        {
            var code = new string(FormCodigo.Where(char.IsDigit).ToArray());
            if (FormCheck.New().When(code.Length != 6, "FormCodigo", "Escriba el código de 6 números que le dio el administrador.").Warn())
            {
                return;
            }
            if (_api is null)
            {
                FormAlertViewModel.Current.ShowError("Para un gasto mayor al tope se necesita internet.", "FormCodigo");
                return;
            }
            gastoId = Guid.NewGuid();
            try
            {
                var autorizacion = await _api.RedeemAutorizacionAsync(new RedeemAutorizacionRequest(code, gastoId.Value, cents));
                autorizacionId = autorizacion.Id;
                autorizadoPor = autorizacion.AutorizadoPor;
            }
            catch (ApiException ex)
            {
                Message = ex.Message;
                FormCodigo = "";
                FormAlertViewModel.Current.ShowError(ex.Message, "FormCodigo");
                return;
            }
            catch (Exception ex) when (ex is System.Net.Http.HttpRequestException or TaskCanceledException)
            {
                Message = "Sin conexión: para un gasto mayor al tope se necesita internet y el código del administrador.";
                FormAlertViewModel.Current.ShowError(Message, "FormCodigo");
                return;
            }
        }

        var result = await _gastos.RegisterAsync(_session, FormFondo?.Id, FormConcepto, FormAmount, FormDate, FormNote, FormComprobante,
            gastoId: gastoId, autorizacionId: autorizacionId);
        if (!result.Success)
        {
            Message = result.Error;
            FormAlertViewModel.Current.ShowError(result.Error);
            return;
        }

        var amount = Sinagua.Core.Cuotas.CuotasDirectory.ParseMoney(FormAmount) ?? 0;
        var notice = $"Se registró un gasto de {PadronDirectory.Money(amount)} del fondo {FormFondo?.Name}."
            + (autorizadoPor is null ? "" : $" Lo autorizó {autorizadoPor}.")
            + (FormComprobante is null ? " Puede adjuntar el comprobante después." : "");
        Message = null;
        IsFormOpen = false;
        Notice = _connection.IsOnline ? notice : $"{notice} Se enviará cuando haya internet.";
        await RefreshAsync();
        await AfterChangeAsync();
    }

    [RelayCommand]
    private async Task VoidAsync()
    {
        if (Selected is not { } row)
        {
            return;
        }

        var result = await _voider.VoidAsync<LocalGasto>(_session, row.Row.Gasto.Id, VoidReason);
        if (!result.Success)
        {
            Message = result.Error;
            return;
        }

        Message = null;
        IsFormOpen = false;
        Selected = null;
        Notice = $"Se anuló el gasto de {row.Monto}; el dinero vuelve a {row.Fondo}."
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
