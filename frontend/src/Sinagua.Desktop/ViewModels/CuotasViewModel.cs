using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Sinagua.Core.Auth;
using Sinagua.Core.Cuotas;
using Sinagua.Core.Movements;
using Sinagua.Core.Padron;
using Sinagua.Core.Sync;

namespace Sinagua.Desktop.ViewModels;

public record MonthOption(int Value, string Label);

/// <summary>
/// Cuotas y cargos (M5): "Cargos por mes" genera el cargo mensual de cada familia y deja ver o
/// anular cargos; "Cuotas" guarda el monto mensual con la fecha desde la que aplica.
/// </summary>
public partial class CuotasViewModel : ViewModelBase
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Current), nameof(IsPeriodos), nameof(IsCuotas))]
    private bool _showCuotas;

    public CuotasViewModel(CuotasDirectory cuotas, MovementVoider voider, UserSession session, ConnectionStatusViewModel connection, SyncService sync)
    {
        Periodos = new PeriodosViewModel(this, cuotas, voider, session, connection);
        Cuotas = new CuotasListViewModel(this, cuotas, session, connection);
        sync.Completed += (_, _) => Dispatcher.UIThread.Post(() => _ = RefreshAsync());
        _ = RefreshAsync();
    }

    public PeriodosViewModel Periodos { get; }

    public CuotasListViewModel Cuotas { get; }

    public ViewModelBase Current => ShowCuotas ? Cuotas : Periodos;

    public bool IsPeriodos
    {
        get => !ShowCuotas;
        set
        {
            if (value) ShowCuotas = false;
            else OnPropertyChanged(nameof(IsPeriodos));
        }
    }

    public bool IsCuotas
    {
        get => ShowCuotas;
        set
        {
            if (value) ShowCuotas = true;
            else OnPropertyChanged(nameof(IsCuotas));
        }
    }

    public static MonthOption[] MonthOptions { get; } = [.. Enumerable.Range(1, 12).Select(m => new MonthOption(m, Capitalize(Months.Name(m))))];

    /// <summary>Del año pasado al siguiente.</summary>
    public static int[] YearOptions { get; } = [.. Enumerable.Range(DateTime.Today.Year - 2, 4)];

    public async Task RefreshAsync()
    {
        await Periodos.RefreshAsync();
        await Cuotas.RefreshAsync();
    }

    public async Task GoToCuotasAndAddAsync()
    {
        ShowCuotas = true;
        await Cuotas.NewCommand.ExecuteAsync(null);
    }

    private static string Capitalize(string text) => char.ToUpperInvariant(text[0]) + text[1..];
}

/// <summary>Lo común: avisos, error del panel y sincronizar después de un cambio.</summary>
public abstract partial class CuotasPageViewModel(CuotasViewModel owner, ConnectionStatusViewModel connection) : ViewModelBase
{
    [ObservableProperty]
    private string? _notice;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMessage))]
    private string? _message;

    [ObservableProperty]
    private bool _isFormOpen;

    public CuotasViewModel Owner { get; } = owner;

    public bool HasMessage => Message is not null;

    protected async Task<bool> DoneAsync(bool success, string? error, string notice, bool close = true)
    {
        if (!success)
        {
            Message = error;
            return false;
        }

        Notice = connection.IsOnline ? notice : notice + " Se enviará cuando haya internet.";
        Message = null;
        if (close)
        {
            IsFormOpen = false;
        }
        await Owner.RefreshAsync();
        await connection.RefreshPendingAsync();
        if (connection.IsOnline)
        {
            _ = connection.SyncNowCommand.ExecuteAsync(null);
        }

        return true;
    }

    protected static string StateLabel(RowState state) => state switch
    {
        RowState.Pending => "Pendiente",
        RowState.Rejected => "No aceptado",
        _ => "",
    };
}

// ---- Cargos por mes ------------------------------------------------------------------------

public class PeriodoRowViewModel(PeriodoRow row)
{
    public LocalPeriodo Periodo { get; } = row.Periodo;

    public string Label => Months.Capitalized(Periodo.Year, Periodo.Month);

    public string AmountLabel => $"{PadronDirectory.Money(Periodo.AmountCents)} por familia";

    public string CargosLabel => row.Cargos == 1 ? "1 familia" : $"{row.Cargos} familias";

    public string TotalLabel => PadronDirectory.Money(row.TotalCents);

    public bool HasVoided => row.Voided > 0;

    public string VoidedLabel => row.Voided == 1 ? "1 anulado" : $"{row.Voided} anulados";

    public bool IsPending => row.State == RowState.Pending;

    public bool IsRejected => row.State == RowState.Rejected;

    public string? Message => row.Message;
}

public class CargoRowViewModel(CargoRow row)
{
    public LocalCargo Cargo { get; } = row.Cargo;

    public string FamiliaName => row.FamiliaName;

    public string ViviendaLabel => row.ViviendaLabel;

    public string AmountLabel => PadronDirectory.Money(Cargo.AmountCents);

    public bool IsVoided => Cargo.IsVoided;

    public string StatusLabel => Cargo.IsVoided ? "Anulado" : "Por pagar";

    public string? VoidReason => Cargo.VoidReason is { } r ? $"Anulado: {r}" : null;

    public bool IsPending => row.State == RowState.Pending;

    public bool IsRejected => row.State == RowState.Rejected;

    public string? Message => row.Message;
}

public partial class PeriodosViewModel : CuotasPageViewModel
{
    private readonly CuotasDirectory _cuotas;
    private readonly MovementVoider _voider;
    private readonly UserSession _session;
    private bool _refreshing;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDetail), nameof(IsGenerating), nameof(FormTitle), nameof(FormSubtitle), nameof(SaveLabel), nameof(HasPreview), nameof(PreviewWarning), nameof(ShowGenerateButton))]
    private PeriodoRowViewModel? _selected;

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

    // Generar
    [ObservableProperty]
    private MonthOption _formMonth;

    [ObservableProperty]
    private int _formYear;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPreview), nameof(PreviewCuota), nameof(PreviewMissing), nameof(PreviewTotal), nameof(PreviewWarning), nameof(CanGenerateMissing), nameof(ShowGenerateButton))]
    private GenerationPreview? _preview;

    // Detalle de un mes
    [ObservableProperty]
    private string _cargoSearch = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(PreviousCargosCommand), nameof(NextCargosCommand))]
    private int _cargoPage = 1;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(NextCargosCommand))]
    private int _cargoPages = 1;

    [ObservableProperty]
    private string _cargoPageLabel = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCargo), nameof(CanVoid))]
    private CargoRowViewModel? _selectedCargo;

    [ObservableProperty]
    private string _voidReason = "";

    public PeriodosViewModel(CuotasViewModel owner, CuotasDirectory cuotas, MovementVoider voider, UserSession session, ConnectionStatusViewModel connection)
        : base(owner, connection)
    {
        _cuotas = cuotas;
        _voider = voider;
        _session = session;
        var today = DateTime.Today;
        _formMonth = CuotasViewModel.MonthOptions[today.Month - 1];
        _formYear = today.Year;
    }

    public ObservableCollection<PeriodoRowViewModel> Rows { get; } = [];

    public ObservableCollection<CargoRowViewModel> Cargos { get; } = [];

    public bool IsDetail => Selected is not null;

    public bool IsGenerating => Selected is null;

    public string FormTitle => Selected is null ? "Generar cargos del mes" : $"Cargos de {Selected.Periodo.Label}";

    public string FormSubtitle => Selected is null
        ? "Se crea un cargo con la cuota vigente para cada familia activa que aún no lo tenga."
        : $"{Selected.AmountLabel} · {Selected.CargosLabel} · {Selected.TotalLabel} por cobrar";

    public string SaveLabel => Selected is null ? "Generar cargos" : "Generar faltantes";

    /// <summary>En el detalle de un mes solo se muestra si hay familias nuevas sin cargo.</summary>
    public bool HasPreview => Preview is not null && (Selected is null || Preview.Missing > 0);

    public bool ShowGenerateButton => Selected is null || CanGenerateMissing;

    public string PreviewCuota => Preview?.Cuota is { } c ? $"{PadronDirectory.Money(c.AmountCents)} al mes" : "Sin cuota";

    public string PreviewMissing => Preview is null ? "" : Preview.Missing == 1 ? "1 familia" : $"{Preview.Missing} familias";

    public string PreviewTotal => Preview is null ? "" : PadronDirectory.Money(Preview.TotalCents);

    public string? PreviewWarning => Preview switch
    {
        null => null,
        _ when Selected is not null => null,
        { Cuota: null } p => $"No hay una cuota vigente para {Months.Label(p.Year, p.Month)}. Regístrela en la pestaña Cuotas.",
        { Missing: 0, AlreadyGenerated: true } p => $"Todas las familias activas ya tienen su cargo de {Months.Label(p.Year, p.Month)}.",
        { Missing: 0 } => "No hay familias activas en el padrón.",
        _ => null,
    };

    public bool CanGenerateMissing => Preview?.CanGenerate == true;

    public bool HasCargo => SelectedCargo is not null;

    public bool CanVoid => SelectedCargo is { IsVoided: false };

    partial void OnFormMonthChanged(MonthOption value) => _ = LoadPreviewAsync();

    partial void OnFormYearChanged(int value) => _ = LoadPreviewAsync();

    partial void OnCargoSearchChanged(string value)
    {
        CargoPage = 1;
        _ = LoadCargosAsync();
    }

    partial void OnSelectedCargoChanged(CargoRowViewModel? value)
    {
        VoidReason = "";
        Message = null;
    }

    partial void OnSelectedChanged(PeriodoRowViewModel? value)
    {
        if (value is null || _refreshing)
        {
            return;
        }

        Message = null;
        CargoSearch = "";
        CargoPage = 1;
        SelectedCargo = null;
        IsFormOpen = true;
        _ = LoadDetailAsync();
    }

    private async Task LoadDetailAsync()
    {
        await LoadCargosAsync();
        if (Selected is { } s)
        {
            Preview = await _cuotas.PreviewAsync(_session, s.Periodo.Year, s.Periodo.Month);
        }
    }

    private async Task LoadPreviewAsync()
    {
        if (Selected is null)
        {
            Preview = await _cuotas.PreviewAsync(_session, FormYear, FormMonth.Value);
        }
    }

    private async Task LoadCargosAsync()
    {
        if (Selected is not { } s)
        {
            return;
        }

        var selectedId = SelectedCargo?.Cargo.Id;
        var page = await _cuotas.ListCargosAsync(_session, s.Periodo.Id, CargoSearch, CargoPage);
        Cargos.Clear();
        foreach (var row in page.Rows)
        {
            Cargos.Add(new CargoRowViewModel(row));
        }
        CargoPage = page.Page;
        CargoPages = page.TotalPages;
        CargoPageLabel = $"{page.Total} cargo(s) · página {page.Page} de {page.TotalPages}";
        SelectedCargo = Cargos.FirstOrDefault(c => c.Cargo.Id == selectedId);
    }

    public async Task RefreshAsync()
    {
        var selectedId = Selected?.Periodo.Id;
        var page = await _cuotas.ListPeriodosAsync(_session, Page);
        _refreshing = true;
        Rows.Clear();
        foreach (var row in page.Rows)
        {
            Rows.Add(new PeriodoRowViewModel(row));
        }
        Page = page.Page;
        TotalPages = page.TotalPages;
        PageLabel = $"Página {page.Page} de {page.TotalPages} · {page.Total} meses";
        EmptyMessage = page.Total == 0 ? "Todavía no se generan cargos. Pulse el botón + para generar los del mes." : null;
        Selected = IsFormOpen && selectedId is not null ? Rows.FirstOrDefault(r => r.Periodo.Id == selectedId) : Selected;
        _refreshing = false;

        if (IsFormOpen)
        {
            if (Selected is not null)
            {
                await LoadDetailAsync();
            }
            else
            {
                await LoadPreviewAsync();
            }
        }
    }

    [RelayCommand]
    private async Task NewAsync()
    {
        Selected = null;
        Message = null;
        IsFormOpen = true;
        await LoadPreviewAsync();
    }

    [RelayCommand]
    private void CloseForm()
    {
        IsFormOpen = false;
        Selected = null;
        SelectedCargo = null;
        Message = null;
    }

    [RelayCommand]
    private async Task GenerateAsync()
    {
        var (year, month) = Selected is { } s ? (s.Periodo.Year, s.Periodo.Month) : (FormYear, FormMonth.Value);
        var result = await _cuotas.GenerateAsync(_session, year, month);
        await DoneAsync(result.Success, result.Error, result.Notice ?? "", close: Selected is null);
    }

    [RelayCommand]
    private Task AddCuotaAsync()
    {
        CloseForm();
        return Owner.GoToCuotasAndAddAsync();
    }

    [RelayCommand]
    private async Task VoidCargoAsync()
    {
        if (SelectedCargo is not { } cargo)
        {
            return;
        }

        var result = await _voider.VoidAsync<LocalCargo>(_session, cargo.Cargo.Id, VoidReason);
        if (await DoneAsync(result.Success, result.Error, $"Se anuló el cargo de {cargo.FamiliaName}.", close: false))
        {
            SelectedCargo = null;
        }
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

    private bool CanCargosBack() => CargoPage > 1;

    [RelayCommand(CanExecute = nameof(CanCargosBack))]
    private async Task PreviousCargosAsync()
    {
        CargoPage--;
        await LoadCargosAsync();
    }

    private bool CanCargosForward() => CargoPage < CargoPages;

    [RelayCommand(CanExecute = nameof(CanCargosForward))]
    private async Task NextCargosAsync()
    {
        CargoPage++;
        await LoadCargosAsync();
    }
}

// ---- Cuotas --------------------------------------------------------------------------------

public class CuotaRowViewModel(CuotaRow row)
{
    public LocalCuota Cuota { get; } = row.Cuota;

    public bool InUse => row.InUse;

    public string AmountLabel => $"{PadronDirectory.Money(Cuota.AmountCents)} al mes";

    public string FromLabel
    {
        get
        {
            var (year, month) = Months.Parse(Cuota.ValidFrom);
            return $"Desde {Months.Label(year, month)}";
        }
    }

    public string Note => Cuota.Note ?? "";

    public bool IsCurrent => row.IsCurrent;

    public bool IsFuture => row.IsFuture;

    public bool IsPast => !row.IsCurrent && !row.IsFuture;

    public bool IsPending => row.State == RowState.Pending;

    public bool IsRejected => row.State == RowState.Rejected;

    public string? Message => row.Message;
}

public partial class CuotasListViewModel : CuotasPageViewModel
{
    private readonly CuotasDirectory _cuotas;
    private readonly UserSession _session;
    private bool _refreshing;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FormTitle), nameof(CanEditAmount), nameof(LockedHint))]
    private CuotaRowViewModel? _selected;

    [ObservableProperty]
    private string _formAmount = "";

    [ObservableProperty]
    private MonthOption _formMonth;

    [ObservableProperty]
    private int _formYear;

    [ObservableProperty]
    private string _formNote = "";

    public CuotasListViewModel(CuotasViewModel owner, CuotasDirectory cuotas, UserSession session, ConnectionStatusViewModel connection)
        : base(owner, connection)
    {
        _cuotas = cuotas;
        _session = session;
        var next = DateTime.Today.AddMonths(1);
        _formMonth = CuotasViewModel.MonthOptions[next.Month - 1];
        _formYear = next.Year;
    }

    public ObservableCollection<CuotaRowViewModel> Rows { get; } = [];

    public string FormTitle => Selected is null ? "Nueva cuota" : "Corregir cuota";

    /// <summary>Una cuota con cargos generados ya no cambia de monto ni de fecha.</summary>
    public bool CanEditAmount => Selected?.InUse != true;

    public string? LockedHint => Selected?.InUse == true
        ? "Ya se generaron cargos con esta cuota: solo se puede cambiar la nota. Para otro monto, registre una cuota nueva a partir de otro mes."
        : null;

    public string? EmptyMessage => Rows.Count == 0 ? "Todavía no hay cuotas. Pulse el botón + para registrar la cuota mensual." : null;

    partial void OnSelectedChanged(CuotaRowViewModel? value)
    {
        if (value is null || _refreshing)
        {
            return;
        }

        var (year, month) = Months.Parse(value.Cuota.ValidFrom);
        FormAmount = (value.Cuota.AmountCents / 100m).ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
        FormMonth = CuotasViewModel.MonthOptions[month - 1];
        FormYear = year;
        FormNote = value.Cuota.Note ?? "";
        Message = null;
        IsFormOpen = true;
    }

    public async Task RefreshAsync()
    {
        var selectedId = Selected?.Cuota.Id;
        var rows = await _cuotas.ListCuotasAsync(_session);
        _refreshing = true;
        Rows.Clear();
        foreach (var row in rows)
        {
            Rows.Add(new CuotaRowViewModel(row));
        }
        Selected = IsFormOpen && selectedId is not null ? Rows.FirstOrDefault(r => r.Cuota.Id == selectedId) : null;
        _refreshing = false;
        OnPropertyChanged(nameof(EmptyMessage));
    }

    [RelayCommand]
    private Task NewAsync()
    {
        Selected = null;
        FormAmount = Rows.FirstOrDefault(r => r.IsCurrent) is { } current ? (current.Cuota.AmountCents / 100m).ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) : "";
        var next = DateTime.Today.AddMonths(1);
        FormMonth = CuotasViewModel.MonthOptions[next.Month - 1];
        FormYear = next.Year;
        FormNote = "";
        Message = null;
        IsFormOpen = true;
        return Task.CompletedTask;
    }

    [RelayCommand]
    private void CloseForm()
    {
        IsFormOpen = false;
        Selected = null;
        Message = null;
    }

    [RelayCommand]
    private async Task SaveAsync()
    {
        var result = Selected is null
            ? await _cuotas.CreateCuotaAsync(_session, FormAmount, FormYear, FormMonth.Value, FormNote)
            : await _cuotas.UpdateCuotaAsync(_session, Selected.Cuota.Id, FormAmount, FormYear, FormMonth.Value, FormNote);

        var notice = Selected is null
            ? $"Cuota registrada: aplica desde {Months.Label(FormYear, FormMonth.Value)}."
            : "Cambios guardados.";
        if (await DoneAsync(result.Success, result.Error, notice))
        {
            Selected = null;
        }
    }
}
