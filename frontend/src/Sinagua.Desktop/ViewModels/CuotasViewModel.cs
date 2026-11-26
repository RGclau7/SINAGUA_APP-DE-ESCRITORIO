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
using System.Collections.Generic;
using System.ComponentModel;
using Sinagua.Core.Sync;

namespace Sinagua.Desktop.ViewModels;

public record MonthOption(int Value, string Label);

/// <summary>
/// Cuotas y cargos (M5): "Cargos por mes" genera el cargo mensual de cada familia y deja ver o
/// anular cargos; "Cuotas" guarda el monto mensual con la fecha desde la que aplica.
/// </summary>
public enum CuotasTab
{
    Meses,
    Multas,
    Historial,
    Ajustes,
}

public partial class CuotasViewModel : ViewModelBase
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Current), nameof(IsMeses), nameof(IsMultas), nameof(IsHistorial), nameof(IsAjustes))]
    private CuotasTab _tab;

    public CuotasViewModel(CuotasDirectory cuotas, MovementVoider voider, PadronDirectory padron, UserSession session, ConnectionStatusViewModel connection, SyncService sync,
        Sinagua.Core.Comunidad.AjustesDirectory? ajustes = null)
    {
        Ajustes = new AjustesViewModel(this, ajustes, session, connection);
        // Lo primero que se ve es "Cómo se cobra": lo demás ya es automático.
        _tab = CuotasTab.Ajustes;
        Periodos = new PeriodosViewModel(this, cuotas, voider, session, connection);
        Multas = new MultasViewModel(this, cuotas, voider, padron, session, connection);
        Cuotas = new CuotasListViewModel(this, cuotas, session, connection);
        sync.Completed += (_, _) => Dispatcher.UIThread.Post(() => _ = RefreshAsync());
        _ = RefreshAsync();
    }

    public PeriodosViewModel Periodos { get; }

    public MultasViewModel Multas { get; }

    public CuotasListViewModel Cuotas { get; }

    public AjustesViewModel Ajustes { get; }

    public ViewModelBase Current => Tab switch
    {
        CuotasTab.Multas => Multas,
        CuotasTab.Historial => Cuotas,
        CuotasTab.Ajustes => Ajustes,
        _ => Periodos,
    };

    public bool IsAjustes
    {
        get => Tab == CuotasTab.Ajustes;
        set => SetTab(value, CuotasTab.Ajustes, nameof(IsAjustes));
    }

    public bool IsMeses
    {
        get => Tab == CuotasTab.Meses;
        set => SetTab(value, CuotasTab.Meses, nameof(IsMeses));
    }

    public bool IsMultas
    {
        get => Tab == CuotasTab.Multas;
        set => SetTab(value, CuotasTab.Multas, nameof(IsMultas));
    }

    public bool IsHistorial
    {
        get => Tab == CuotasTab.Historial;
        set => SetTab(value, CuotasTab.Historial, nameof(IsHistorial));
    }

    private void SetTab(bool selected, CuotasTab tab, string property)
    {
        if (selected)
        {
            Tab = tab;
        }
        else
        {
            OnPropertyChanged(property);
        }
    }

    public static MonthOption[] MonthOptions { get; } = [.. Enumerable.Range(1, 12).Select(m => new MonthOption(m, Capitalize(Months.Name(m))))];

    /// <summary>Del año pasado al siguiente.</summary>
    public static int[] YearOptions { get; } = [.. Enumerable.Range(DateTime.Today.Year - 2, 4)];

    public async Task RefreshAsync()
    {
        await Periodos.RefreshAsync();
        await Multas.RefreshAsync();
        await Cuotas.RefreshAsync();
        await Ajustes.RefreshAsync();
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
            FormAlertViewModel.Current.ShowError(error);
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
    [NotifyPropertyChangedFor(nameof(HasPreview), nameof(PreviewMissing), nameof(PreviewTotal), nameof(PreviewWarning), nameof(CanGenerateMissing), nameof(ShowGenerateButton), nameof(SaveLabel))]
    private GenerationPreview? _preview;

    /// <summary>Monto por familia del mes (viene puesto el de la cuota vigente).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PreviewTotal))]
    private string _formAmount = "";

    /// <summary>El mes ya se asignó: su monto ya no cambia.</summary>
    [ObservableProperty]
    private bool _amountFixed;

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

    public string FormTitle => Selected is null ? "Asignar cuota del mes" : $"Cuota de {Selected.Periodo.Label}";

    public string FormSubtitle => Selected is null
        ? "Elija el mes y el monto: cada familia activa quedará debiendo esa cuota."
        : $"{Selected.AmountLabel} · {Selected.CargosLabel} · {Selected.TotalLabel} por cobrar";

    public string SaveLabel => Selected is not null ? "Asignar a las familias nuevas"
        : Preview is { Missing: > 0 } p ? (p.Missing == 1 ? "Asignar a 1 familia" : $"Asignar a {p.Missing} familias")
        : "Asignar cuota";

    /// <summary>En el detalle de un mes solo se muestra si hay familias nuevas sin cargo.</summary>
    public bool HasPreview => Preview is not null && (Selected is null || Preview.Missing > 0);

    public bool ShowGenerateButton => Selected is null || CanGenerateMissing;

    public string PreviewMissing => Preview is null ? "" : Preview.Missing == 1 ? "1 familia" : $"{Preview.Missing} familias";

    public string PreviewTotal => Preview is null ? ""
        : Selected is null ? (CuotasDirectory.ParseMoney(FormAmount) is { } cents ? PadronDirectory.Money(cents * Preview.Missing) : "—")
        : PadronDirectory.Money(Preview.TotalCents);

    public string? PreviewWarning => Preview switch
    {
        null => null,
        _ when Selected is not null => null,
        { Missing: 0, AlreadyGenerated: true } p => $"Todas las familias activas ya tienen su cuota de {Months.Label(p.Year, p.Month)}.",
        { Missing: 0 } => "No hay familias activas en el padrón.",
        _ => null,
    };

    public bool CanGenerateMissing => Preview is { Missing: > 0 } && (Selected is not null || Preview.Cuota is not null || !string.IsNullOrWhiteSpace(FormAmount));

    public bool HasCargo => SelectedCargo is not null;

    public bool CanVoid => SelectedCargo is { IsVoided: false };

    partial void OnFormMonthChanged(MonthOption value) => _ = LoadPreviewAsync();

    partial void OnFormYearChanged(int value) => _ = LoadPreviewAsync();

    partial void OnFormAmountChanged(string value)
    {
        OnPropertyChanged(nameof(CanGenerateMissing));
        OnPropertyChanged(nameof(ShowGenerateButton));
    }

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
            var suggested = await _cuotas.SuggestedAmountAsync(FormYear, FormMonth.Value);
            AmountFixed = suggested.Fixed;
            FormAmount = suggested.Cents is { } cents ? (cents / 100m).ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) : "";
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
        EmptyMessage = page.Total == 0 ? "Todavía no hay periodos. Se generan solos según \"Cómo se cobra\"." : null;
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
        var result = Selected is { } s
            ? await _cuotas.GenerateAsync(_session, s.Periodo.Year, s.Periodo.Month)
            : await _cuotas.AssignMonthAsync(_session, FormYear, FormMonth.Value, FormAmount);
        await DoneAsync(result.Success, result.Error, result.Notice ?? "", close: Selected is null);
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

// ---- Multas -------------------------------------------------------------------------------

public class MultaRowViewModel(CargoRow row)
{
    public LocalCargo Cargo { get; } = row.Cargo;

    public string FamiliaName => row.FamiliaName;

    public string ViviendaLabel => row.ViviendaLabel;

    public string Description => Cargo.Description ?? "";

    public string MonthLabel => Months.Capitalized(Cargo.Year, Cargo.Month);

    public string AmountLabel => PadronDirectory.Money(Cargo.AmountCents);

    public bool IsVoided => Cargo.IsVoided;

    public string StatusLabel => Cargo.IsVoided ? "Anulada" : "Por pagar";

    public string? VoidReason => Cargo.VoidReason is { } r ? $"Anulada: {r}" : null;

    public bool IsPending => row.State == RowState.Pending;

    public bool IsRejected => row.State == RowState.Rejected;

    public string? Message => row.Message;
}

public partial class FamiliaOptionViewModel(PadronOption option) : ObservableObject
{
    [ObservableProperty]
    private bool _isChecked;

    public Guid Id => option.Id;

    public string Label => option.Label;
}

/// <summary>
/// Multas: se asignan a una o varias familias con su motivo, monto y mes. Quedan como un cargo
/// más de la familia (se cobran junto con sus cuotas) y se anulan con motivo.
/// </summary>
public partial class MultasViewModel : CuotasPageViewModel
{
    private readonly CuotasDirectory _cuotas;
    private readonly MovementVoider _voider;
    private readonly PadronDirectory _padron;
    private readonly UserSession _session;
    private List<PadronOption> _allFamilias = [];
    private bool _refreshing;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsNew), nameof(IsDetail), nameof(FormTitle), nameof(FormSubtitle), nameof(CanVoid))]
    private MultaRowViewModel? _selected;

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
    private string _familiaSearch = "";

    [ObservableProperty]
    private string _formDescription = "";

    [ObservableProperty]
    private string _formAmount = "";

    [ObservableProperty]
    private MonthOption _formMonth;

    [ObservableProperty]
    private int _formYear;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SaveLabel))]
    private int _checkedCount;

    [ObservableProperty]
    private string _voidReason = "";

    public MultasViewModel(CuotasViewModel owner, CuotasDirectory cuotas, MovementVoider voider, PadronDirectory padron, UserSession session, ConnectionStatusViewModel connection)
        : base(owner, connection)
    {
        _cuotas = cuotas;
        _voider = voider;
        _padron = padron;
        _session = session;
        _formMonth = CuotasViewModel.MonthOptions[DateTime.Today.Month - 1];
        _formYear = DateTime.Today.Year;
    }

    public ObservableCollection<MultaRowViewModel> Rows { get; } = [];

    public ObservableCollection<FamiliaOptionViewModel> Familias { get; } = [];

    public bool IsNew => Selected is null;

    public bool IsDetail => Selected is not null;

    public bool CanVoid => Selected is { IsVoided: false };

    public string FormTitle => Selected is null ? "Asignar multa" : $"Multa de {Selected.FamiliaName}";

    public string FormSubtitle => Selected is null
        ? "Elija las familias, el motivo y el monto. La multa se cobra junto con sus cuotas."
        : $"{Selected.Description} · {Selected.MonthLabel} · {Selected.AmountLabel}";

    public string SaveLabel => CheckedCount switch
    {
        0 => "Asignar multa",
        1 => "Asignar a 1 familia",
        var n => $"Asignar a {n} familias",
    };

    partial void OnSearchChanged(string value)
    {
        Page = 1;
        _ = RefreshAsync();
    }

    partial void OnFamiliaSearchChanged(string value) => FilterFamilias();

    partial void OnSelectedChanged(MultaRowViewModel? value)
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
        var page = await _cuotas.ListMultasAsync(_session, Search, Page);
        var selectedId = Selected?.Cargo.Id;
        _refreshing = true;
        Rows.Clear();
        foreach (var row in page.Rows)
        {
            Rows.Add(new MultaRowViewModel(row));
        }
        Selected = IsFormOpen && selectedId is not null ? Rows.FirstOrDefault(r => r.Cargo.Id == selectedId) : null;
        _refreshing = false;
        Page = page.Page;
        TotalPages = page.TotalPages;
        PageLabel = $"Página {page.Page} de {page.TotalPages} · {page.Total} multas";
        EmptyMessage = page.Total > 0 ? null
            : string.IsNullOrWhiteSpace(Search) ? "No hay multas. Pulse el botón + para asignar una." : "No hay multas que coincidan con la búsqueda.";
    }

    [RelayCommand]
    private async Task NewAsync()
    {
        Selected = null;
        FormDescription = "";
        FormAmount = "";
        FormMonth = CuotasViewModel.MonthOptions[DateTime.Today.Month - 1];
        FormYear = DateTime.Today.Year;
        FamiliaSearch = "";
        _allFamilias = [.. await _padron.ActiveFamiliasAsync()];
        FilterFamilias(clear: true);
        Message = null;
        IsFormOpen = true;
    }

    private readonly HashSet<Guid> _checked = [];

    private void FilterFamilias(bool clear = false)
    {
        if (clear)
        {
            _checked.Clear();
        }
        foreach (var option in Familias)
        {
            option.PropertyChanged -= OnFamiliaChanged;
        }
        Familias.Clear();
        foreach (var f in _allFamilias.Where(f => PadronDirectory.SearchMatches(FamiliaSearch, f.Label)))
        {
            var vm = new FamiliaOptionViewModel(f) { IsChecked = _checked.Contains(f.Id) };
            vm.PropertyChanged += OnFamiliaChanged;
            Familias.Add(vm);
        }
        CheckedCount = _checked.Count;
    }

    private void OnFamiliaChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (sender is FamiliaOptionViewModel option && e.PropertyName == nameof(FamiliaOptionViewModel.IsChecked))
        {
            if (option.IsChecked)
            {
                _checked.Add(option.Id);
            }
            else
            {
                _checked.Remove(option.Id);
            }
            CheckedCount = _checked.Count;
        }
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
        var check = FormCheck.New()
            .When(_checked.Count == 0, "FamiliaSearch", "Elija al menos una familia.")
            .Text(FormDescription, "FormDescription", "Escriba el motivo de la multa.")
            .Money(FormAmount, "FormAmount", "Escriba el monto de la multa");
        if (check.Warn())
        {
            Message = check.First;
            return;
        }

        var result = await _cuotas.CreateMultasAsync(_session, [.. _checked], FormDescription, FormAmount, FormYear, FormMonth.Value);
        await DoneAsync(result.Success, result.Error, result.Notice ?? "");
    }

    [RelayCommand]
    private async Task VoidAsync()
    {
        if (Selected is { } multa)
        {
            var result = await _voider.VoidAsync<LocalCargo>(_session, multa.Cargo.Id, VoidReason);
            await DoneAsync(result.Success, result.Error, $"Se anuló la multa de {multa.FamiliaName}.");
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
}

// ---- Cómo se cobra -------------------------------------------------------------------------

public record PeriodicidadOption(int Meses, string Label);

/// <summary>Un paquete de casa en la lista editable: nombre, cuántas familias caben y cuota al mes.</summary>
public partial class PaqueteRowViewModel(string id, bool isNew) : ObservableObject
{
    [ObservableProperty]
    private string _name = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FamiliasLabel))]
    private int _familias = 1;

    /// <summary>Pesos al mes (obligatorio en un paquete activo).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CuotaLabel))]
    private string _cuota = "";

    /// <summary>Para verlo guardado: "$150.00".</summary>
    public string CuotaLabel => CuotasDirectory.ParseMoney(Cuota) is { } c ? PadronDirectory.Money(c) : "Sin cuota";

    public string FamiliasLabel => Familias == 1 ? "Cabe 1 familia" : $"Caben {Familias} familias";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsInactive))]
    private bool _activo = true;

    public bool IsInactive => !Activo;

    public string Id { get; } = id;

    /// <summary>Claves de sus campos para el aviso "Falta completar".</summary>
    public string NameField => $"paquete-nombre-{Id}";

    public string CuotaField => $"paquete-cuota-{Id}";

    /// <summary>Un paquete que ya existe no se borra (las casas lo guardan): se desactiva.</summary>
    public bool IsNew { get; } = isNew;
}

/// <summary>Un día del mes en el calendario de días de pago.</summary>
public partial class PayDayViewModel(int day) : ObservableObject
{
    [ObservableProperty]
    private bool _isChecked;

    public int Day { get; } = day;
}

/// <summary>
/// "Cómo se cobra": preguntas sencillas que la comunidad responde una vez (cuánto paga cada
/// titular, cada cuándo, qué días se recibe el pago, si se cobra fuera de esos días, la multa y
/// cuántos periodos se pueden adelantar). Las cuotas y multas se generan solas con esto.
/// </summary>
public partial class AjustesViewModel : CuotasPageViewModel
{
    private readonly Sinagua.Core.Comunidad.AjustesDirectory? _ajustes;
    private readonly UserSession _session;
    private bool _loading;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Preview))]
    private string _formCuota = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Preview))]
    private PeriodicidadOption _formPeriodicidad;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Preview), nameof(FueraNo))]
    private bool _fueraSi = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Preview))]
    private string _formMulta = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Preview))]
    private int _formAdelanto = 3;

    [ObservableProperty]
    private string _summary = "";

    /// <summary>Todavía no se configura: sin días de pago o con paquetes sin precio.</summary>
    [ObservableProperty]
    private bool _needsSetup;

    [ObservableProperty]
    private string _cobradores = "";

    /// <summary>Tope de salidas del cobrador sin autorización (vacío = sin tope).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TopeHint))]
    private string _formTope = "";

    /// <summary>
    /// La pantalla se muestra guardada (solo lectura). Con «Editar» se pueden cambiar todos los
    /// datos a la vez; nada se guarda hasta «Revisar y guardar todo» y la confirmación.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanEdit), nameof(ShowEditButton), nameof(PreviewTitle))]
    private bool _isEditing;

    /// <summary>Ventana «¿Guardar estos cambios?» con lo que cambia: cómo estaba y cómo quedará.</summary>
    [ObservableProperty]
    private bool _isConfirming;

    /// <summary>Cuándo y quién guardó por última vez (texto para la pantalla).</summary>
    [ObservableProperty]
    private string _savedLabel = "";

    // Cómo se ve guardado (solo lectura): los datos en texto, sin cajas.
    [ObservableProperty]
    private string _verCada = "";

    [ObservableProperty]
    private string _verDias = "";

    [ObservableProperty]
    private string _verFuera = "";

    [ObservableProperty]
    private string _verMulta = "";

    [ObservableProperty]
    private string _verAdelanto = "";

    [ObservableProperty]
    private string _verTope = "";

    /// <summary>Lo que cambió respecto a lo guardado, para confirmar antes de guardar.</summary>
    public ObservableCollection<CambioRow> Cambios { get; } = [];

    private Sinagua.Core.Comunidad.LocalAjustes? _saved;

    public string TopeHint => CuotasDirectory.ParseMoney(FormTope) is { } t
        ? $"Si un cobrador registra una salida de más de {PadronDirectory.Money(t)}, necesitará un código que usted genera en Autorizaciones."
        : "Sin tope: los cobradores registran salidas de cualquier monto.";

    /// <summary>Paquetes de casa: cuántas familias caben y cuánto se paga al mes.</summary>
    public ObservableCollection<PaqueteRowViewModel> Paquetes { get; } = [];

    public static int[] FamiliasOpciones { get; } = [.. Enumerable.Range(1, Sinagua.Core.Comunidad.Paquete.MaxFamilias)];

    public AjustesViewModel(CuotasViewModel owner, Sinagua.Core.Comunidad.AjustesDirectory? ajustes, UserSession session, ConnectionStatusViewModel connection)
        : base(owner, connection)
    {
        _ajustes = ajustes;
        _session = session;
        _formPeriodicidad = Periodicidades[0];
        foreach (var day in Enumerable.Range(1, 31))
        {
            var vm = new PayDayViewModel(day) { IsChecked = day <= 10 };
            vm.PropertyChanged += (_, _) => OnPropertyChanged(nameof(Preview));
            Days.Add(vm);
        }
    }

    public static PeriodicidadOption[] Periodicidades { get; } =
    [
        new(1, "Cada mes"),
        new(2, "Cada 2 meses"),
        new(3, "Cada 3 meses"),
        new(4, "Cada 4 meses"),
        new(6, "Cada 6 meses"),
        new(12, "Cada año"),
    ];

    public static int[] Adelantos { get; } = [.. Enumerable.Range(0, 13)];

    public ObservableCollection<PayDayViewModel> Days { get; } = [];

    public bool FueraNo
    {
        get => !FueraSi;
        set => FueraSi = !value;
    }

    /// <summary>Solo el administrador puede cambiar cómo se cobra.</summary>
    public bool IsAdmin => _session.Panel == Panels.Admin;

    /// <summary>Los campos se pueden escribir solo mientras se edita.</summary>
    public bool CanEdit => IsAdmin && IsEditing;

    public bool ShowEditButton => IsAdmin && !IsEditing;

    public string PreviewTitle => IsEditing ? "ASÍ QUEDARÁ" : "ASÍ SE COBRA HOY";

    /// <summary>Cómo quedaría, en palabras, mientras se llena.</summary>
    public string Preview => Sinagua.Core.Comunidad.AjustesDirectory.Describe(new Sinagua.Core.Comunidad.LocalAjustes
    {
        CuotaCents = CuotasDirectory.ParseMoney(FormCuota),
        PeriodicidadMeses = FormPeriodicidad.Meses,
        DiasPago = [.. Days.Where(d => d.IsChecked).Select(d => d.Day)],
        CobroFueraDeDias = FueraSi,
        MultaCents = CuotasDirectory.ParseMoney(FormMulta) ?? 0,
        MesesAdelanto = FormAdelanto,
    });

    [RelayCommand]
    private void Days1To10() => SetDays(d => d <= 10);

    [RelayCommand]
    private void AllMonth() => SetDays(_ => true);

    [RelayCommand]
    private void NoDays() => SetDays(_ => false);

    private void SetDays(Func<int, bool> on)
    {
        foreach (var day in Days)
        {
            day.IsChecked = on(day.Day);
        }
    }

    /// <summary>
    /// Vuelve a leer lo guardado. Mientras se edita no se tocan los campos (para no borrar lo que
    /// el administrador está escribiendo), salvo que se pida con <paramref name="force"/>.
    /// </summary>
    public async Task RefreshAsync(bool force = false)
    {
        if (_ajustes is null || _loading)
        {
            return;
        }

        _loading = true;
        try
        {
            var a = await _ajustes.GetAsync();
            Cobradores = a.Cobradores.Count == 0 ? "Todavía no hay cobradores registrados." : string.Join(", ", a.Cobradores);
            if (IsEditing && !force)
            {
                return;
            }

            _saved = a;
            FormCuota = a.CuotaCents is { } c ? Pesos(c) : "";
            FormPeriodicidad = Periodicidades.FirstOrDefault(p => p.Meses == a.PeriodicidadMeses) ?? Periodicidades[0];
            var dias = a.DiasPago;
            SetDays(d => dias.Contains(d));
            FueraSi = a.CobroFueraDeDias;
            FormMulta = a.MultaCents == 0 ? "0" : Pesos(a.MultaCents);
            FormAdelanto = Math.Clamp(a.MesesAdelanto, 0, 12);
            FormTope = a.TopeEgresoCents is { } t ? Pesos(t) : "";
            Summary = Sinagua.Core.Comunidad.AjustesDirectory.Describe(a);
            NeedsSetup = Sinagua.Core.Comunidad.AjustesDirectory.NeedsSetup(a);
            var when = a.UpdatedAt.ToLocalTime().ToString("d 'de' MMMM 'a las' HH:mm", new System.Globalization.CultureInfo("es-MX"));
            SavedLabel = NeedsSetup
                ? "Todavía no se ha guardado cómo se cobra."
                : $"Guardado el {when}. Todo lo que ve aquí está guardado.";
            VerCada = FormPeriodicidad.Label;
            VerDias = DiasLabel(a.DiasPago);
            VerFuera = a.CobroFueraDeDias ? "Sí, cualquier día" : "No, solo esos días";
            VerMulta = a.MultaCents == 0 ? "Sin multa" : PadronDirectory.Money(a.MultaCents);
            VerAdelanto = a.MesesAdelanto switch { 0 => "No se adelanta", 1 => "1 periodo", var n => $"{n} periodos" };
            VerTope = a.TopeEgresoCents is { } tc ? PadronDirectory.Money(tc) : "Sin límite";
            Paquetes.Clear();
            foreach (var p in a.Paquetes)
            {
                Paquetes.Add(new PaqueteRowViewModel(p.Id, isNew: false)
                {
                    Name = p.Name,
                    Familias = p.Familias,
                    Cuota = p.CuotaCents is { } pc ? Pesos(pc) : "",
                    Activo = p.Activo,
                });
            }

            // La primera vez se empieza ya editando: no hay nada guardado que proteger.
            IsConfirming = false;
            IsEditing = IsAdmin && NeedsSetup;
        }
        finally
        {
            _loading = false;
        }
    }

    private static string Pesos(long cents) => (cents / 100m).ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);

    [RelayCommand]
    private void Edit()
    {
        if (!IsAdmin)
        {
            return;
        }
        Notice = null;
        Message = null;
        IsEditing = true;
    }

    /// <summary>Deja todo como estaba guardado.</summary>
    [RelayCommand]
    private async Task CancelEditAsync()
    {
        Message = null;
        IsConfirming = false;
        IsEditing = false;
        await RefreshAsync(force: true);
    }

    [RelayCommand]
    private void AddPaquete()
        => Paquetes.Add(new PaqueteRowViewModel($"p-{Guid.NewGuid().ToString("N")[..8]}", isNew: true) { Name = $"Paquete {Paquetes.Count + 1}", Familias = 1 });

    [RelayCommand]
    private void RemovePaquete(PaqueteRowViewModel row)
    {
        if (row.IsNew)
        {
            Paquetes.Remove(row);
        }
    }

    /// <summary>Revisa que no falte nada y muestra qué cambió (cómo estaba y cómo quedará) para confirmar.</summary>
    [RelayCommand]
    private async Task ReviewAsync()
    {
        if (_ajustes is null || !CanEdit)
        {
            return;
        }

        var check = FormCheck.New()
            .When(!Days.Any(d => d.IsChecked), "PayDays", "Marque los días del mes en que se recibe el pago.");
        foreach (var row in Paquetes)
        {
            var label = string.IsNullOrWhiteSpace(row.Name) ? "un paquete sin nombre" : $"«{row.Name.Trim()}»";
            check.Text(row.Name, row.NameField, "Escriba el nombre de cada paquete.");
            if (row.Activo)
            {
                check.Money(row.Cuota, row.CuotaField, $"Ponga la cuota al mes de {label}");
            }
        }
        if (check.Warn())
        {
            Message = check.First;
            return;
        }
        if (!string.IsNullOrWhiteSpace(FormMulta) && CuotasDirectory.ParseMoney(FormMulta) is null or < 0)
        {
            Message = "Escriba la multa en pesos, por ejemplo 50 (o 0 si no hay multa).";
            return;
        }
        if (!string.IsNullOrWhiteSpace(FormTope) && CuotasDirectory.ParseMoney(FormTope) is null or < 0)
        {
            Message = "Escriba el límite para cobradores en pesos, por ejemplo 500 (o déjelo vacío si no hay límite).";
            return;
        }

        var saved = _saved ?? await _ajustes.GetAsync();
        Cambios.Clear();
        foreach (var c in DescribeChanges(saved))
        {
            Cambios.Add(c);
        }
        Message = null;
        if (Cambios.Count == 0 && !NeedsSetup)
        {
            Notice = "No cambió nada: todo sigue igual que antes.";
            IsEditing = false;
            return;
        }
        if (Cambios.Count == 0)
        {
            Cambios.Add(new CambioRow("Cómo se cobra", "Sin guardar", "Así como se ve"));
        }
        IsConfirming = true;
    }

    [RelayCommand]
    private void BackToEdit() => IsConfirming = false;

    /// <summary>Guarda todo junto: paquetes, días, multa, adelantos y el límite de los cobradores.</summary>
    [RelayCommand]
    private async Task ConfirmSaveAsync()
    {
        if (_ajustes is null || !CanEdit)
        {
            return;
        }
        IsConfirming = false;

        // Primero los paquetes (el servidor valida los precios junto con lo demás).
        if (PaquetesChanged(_saved?.Paquetes ?? (await _ajustes.GetAsync()).Paquetes))
        {
            var list = Paquetes.Select(r => new Sinagua.Core.Comunidad.Paquete(r.Id, r.Name, r.Familias,
                string.IsNullOrWhiteSpace(r.Cuota) ? null : CuotasDirectory.ParseMoney(r.Cuota), r.Activo)).ToList();
            var paquetes = await _ajustes.UpdatePaquetesAsync(_session, list);
            if (!paquetes.Success)
            {
                Message = paquetes.Error;
                FormAlertViewModel.Current.ShowError(paquetes.Error);
                return;
            }
        }

        // Todo lo escrito se manda tal cual; el límite vacío quiere decir «sin límite».
        var result = await _ajustes.UpdateAsync(_session, "", FormPeriodicidad.Meses, [.. Days.Where(d => d.IsChecked).Select(d => d.Day)],
            FueraSi, FormMulta, FormAdelanto, FormTope ?? "");
        if (await DoneAsync(result.Success, result.Error, "Listo: todo quedó guardado.", close: false))
        {
            // El aviso verde de arriba ya dice que está guardado; solo se deja el aviso sin internet.
            if (Notice is { } n && !n.Contains("internet"))
            {
                Notice = null;
            }
            IsEditing = false;
            await RefreshAsync(force: true);
        }
    }

    private bool PaquetesChanged(IReadOnlyList<Sinagua.Core.Comunidad.Paquete> stored)
        => Paquetes.Count != stored.Count || Paquetes.Any(r => stored.FirstOrDefault(p => p.Id == r.Id) is not { } sp
            || sp.Name != r.Name.Trim() || sp.Familias != r.Familias || sp.Activo != r.Activo || sp.CuotaCents != CuotasDirectory.ParseMoney(r.Cuota));

    /// <summary>Lista en palabras de lo que cambió respecto a lo guardado.</summary>
    private List<CambioRow> DescribeChanges(Sinagua.Core.Comunidad.LocalAjustes saved)
    {
        var list = new List<CambioRow>();
        void Add(string what, string before, string after)
        {
            if (before != after)
            {
                list.Add(new CambioRow(what, before, after));
            }
        }

        string Periodo(int meses) => Periodicidades.FirstOrDefault(p => p.Meses == meses)?.Label ?? $"Cada {meses} meses";
        string Multa(long? cents) => cents is null or 0 ? "Sin multa" : PadronDirectory.Money(cents.Value);
        string Tope(long? cents) => cents is { } t ? PadronDirectory.Money(t) : "Sin límite";
        string Cuota(long? cents) => cents is { } v ? PadronDirectory.Money(v) : "Sin cuota";

        Add("Cada cuándo", Periodo(saved.PeriodicidadMeses), FormPeriodicidad.Label);
        Add("Días de pago", DiasLabel(saved.DiasPago), DiasLabel([.. Days.Where(d => d.IsChecked).Select(d => d.Day)]));
        Add("¿Se cobra fuera de esos días?", saved.CobroFueraDeDias ? "Sí" : "No", FueraSi ? "Sí" : "No");
        Add("Multa por atraso", Multa(saved.MultaCents), Multa(CuotasDirectory.ParseMoney(FormMulta) ?? 0));
        Add("Periodos que se pueden adelantar", saved.MesesAdelanto.ToString(), FormAdelanto.ToString());
        Add("Límite autorizado para cobradores", Tope(saved.TopeEgresoCents),
            Tope(string.IsNullOrWhiteSpace(FormTope) ? null : CuotasDirectory.ParseMoney(FormTope)));

        foreach (var r in Paquetes)
        {
            var name = r.Name.Trim();
            if (saved.Paquetes.FirstOrDefault(p => p.Id == r.Id) is not { } sp)
            {
                Add($"Paquete nuevo «{name}»", "No existía", $"{Cuota(CuotasDirectory.ParseMoney(r.Cuota))}, caben {r.Familias}");
                continue;
            }
            Add($"{sp.Name} · nombre", sp.Name, name);
            Add($"{name} · cuota al mes", Cuota(sp.CuotaCents), Cuota(CuotasDirectory.ParseMoney(r.Cuota)));
            Add($"{name} · familias que caben", sp.Familias.ToString(), r.Familias.ToString());
            Add($"{name} · se puede elegir", sp.Activo ? "Sí" : "No", r.Activo ? "Sí" : "No");
        }
        return list;
    }

    /// <summary>"Del 1 al 10", "5 y 20", "1 al 5, 15"…</summary>
    public static string DiasLabel(IReadOnlyCollection<int> dias)
    {
        if (dias.Count == 0)
        {
            return "Ninguno";
        }
        var sorted = dias.Distinct().Order().ToList();
        var parts = new List<string>();
        for (var i = 0; i < sorted.Count;)
        {
            var j = i;
            while (j + 1 < sorted.Count && sorted[j + 1] == sorted[j] + 1)
            {
                j++;
            }
            parts.Add(j - i >= 2 ? $"{sorted[i]} al {sorted[j]}" : j > i ? $"{sorted[i]}, {sorted[j]}" : $"{sorted[i]}");
            i = j + 1;
        }
        var text = string.Join(", ", parts);
        return parts.Count == 1 && text.Contains(" al ") ? "Del " + text : text;
    }
}

/// <summary>Un cambio para la ventana de confirmación: qué, cómo estaba y cómo quedará.</summary>
public record CambioRow(string What, string Before, string After);
