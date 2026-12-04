using System;
using System.Threading.Tasks;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Sinagua.Core.Auth;
using Sinagua.Core.Padron;
using Sinagua.Core.Sync;

namespace Sinagua.Desktop.ViewModels;

public enum PadronTab
{
    Familias,
    Habitantes,
    Viviendas,
}

public record StatusOption(PadronStatus Value, string Label);

/// <summary>
/// Padrón (M4, CDU3 a CDU5): tres pestañas sobre la misma pantalla. Familias es la principal
/// (alta de familia con su titular y domicilio); habitantes y viviendas se consultan y corrigen
/// en las otras dos. Todo trabaja sobre SQLite; la sincronización corre aparte.
/// </summary>
public partial class PadronViewModel : ViewModelBase
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Current), nameof(IsFamilias), nameof(IsHabitantes), nameof(IsViviendas))]
    private PadronTab _tab;

    public PadronViewModel(PadronDirectory padron, UserSession session, ConnectionStatusViewModel connection, SyncService sync)
    {
        Familias = new FamiliasViewModel(this, padron, session, connection);
        Habitantes = new HabitantesViewModel(this, padron, session, connection);
        Viviendas = new ViviendasViewModel(this, padron, session, connection);
        ReloadOnSync(sync, RefreshAsync);
        _ = RefreshAsync();
    }

    public FamiliasViewModel Familias { get; }

    public HabitantesViewModel Habitantes { get; }

    public ViviendasViewModel Viviendas { get; }

    public PadronListViewModel Current => Tab switch
    {
        PadronTab.Habitantes => Habitantes,
        PadronTab.Viviendas => Viviendas,
        _ => Familias,
    };

    // Para los botones del selector de pestañas (ToggleButton.IsChecked).
    public bool IsFamilias
    {
        get => Tab == PadronTab.Familias;
        set => SetTab(value, PadronTab.Familias);
    }

    public bool IsHabitantes
    {
        get => Tab == PadronTab.Habitantes;
        set => SetTab(value, PadronTab.Habitantes);
    }

    public bool IsViviendas
    {
        get => Tab == PadronTab.Viviendas;
        set => SetTab(value, PadronTab.Viviendas);
    }

    private void SetTab(bool selected, PadronTab tab)
    {
        if (selected)
        {
            Tab = tab;
        }
        else
        {
            // Volver a pulsar la pestaña elegida no la deja sin marcar.
            OnPropertyChanged(tab switch { PadronTab.Habitantes => nameof(IsHabitantes), PadronTab.Viviendas => nameof(IsViviendas), _ => nameof(IsFamilias) });
        }
    }

    partial void OnTabChanged(PadronTab value) => _ = Current.RefreshAsync();

    public async Task RefreshAsync()
    {
        await Familias.RefreshAsync();
        await Habitantes.RefreshAsync();
        await Viviendas.RefreshAsync();
    }

    /// <summary>Desde una familia: abre el alta de un integrante ya con esa familia elegida.</summary>
    public async Task AddMemberAsync(Guid familiaId)
    {
        Tab = PadronTab.Habitantes;
        await Habitantes.NewForFamiliaAsync(familiaId);
    }

    /// <summary>Desde una vivienda: abre el alta de una familia en ese domicilio.</summary>
    public async Task AddFamilyAtAsync(Guid viviendaId)
    {
        Tab = PadronTab.Familias;
        await Familias.NewAtViviendaAsync(viviendaId);
    }
}

/// <summary>
/// Lo común a las tres pestañas: búsqueda y filtro, páginas de 20, panel lateral, baja con
/// motivo (y confirmación si hay adeudo), reactivación y descarte de altas rechazadas.
/// </summary>
public abstract partial class PadronListViewModel : ViewModelBase
{
    protected readonly PadronDirectory Padron;
    protected readonly UserSession Session;
    protected readonly ConnectionStatusViewModel Connection;
    protected bool Refreshing;

    [ObservableProperty]
    private string _search = "";

    [ObservableProperty]
    private StatusOption _statusFilter;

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

    /// <summary>Confirmación sobre la tabla (ej. "Familia registrada").</summary>
    [ObservableProperty]
    private string? _notice;

    /// <summary>Error del formulario (dentro del panel).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMessage))]
    private string? _message;

    [ObservableProperty]
    private bool _isFormOpen;

    /// <summary>Se está pidiendo el motivo de la baja.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowRecordActions))]
    private bool _isDeactivating;

    [ObservableProperty]
    private string _deactivationReason = "";

    /// <summary>Aviso de adeudo antes de dar de baja.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDebtWarning), nameof(ConfirmDeactivateLabel))]
    private string? _debtWarning;

    protected PadronListViewModel(PadronViewModel owner, PadronDirectory padron, UserSession session, ConnectionStatusViewModel connection)
    {
        Owner = owner;
        Padron = padron;
        Session = session;
        Connection = connection;
        _statusFilter = Statuses[0];
    }

    public PadronViewModel Owner { get; }

    public static StatusOption[] Statuses { get; } =
    [
        new(PadronStatus.Active, "Activos"),
        new(PadronStatus.Inactive, "Dados de baja"),
        new(PadronStatus.All, "Todos"),
    ];

    public bool HasMessage => Message is not null;

    public bool HasDebtWarning => DebtWarning is not null;

    public string ConfirmDeactivateLabel => HasDebtWarning ? "Dar de baja de todos modos" : "Confirmar baja";

    /// <summary>Entidad del contrato de sincronización (viviendas, familias, habitantes).</summary>
    protected abstract string EntityName { get; }

    /// <summary>Registro abierto en el panel (null en un alta).</summary>
    protected abstract PadronRecord? SelectedRecord { get; }

    protected abstract RowState? SelectedState { get; }

    public bool IsEditing => SelectedRecord is not null;

    public bool SelectedIsActive => SelectedRecord?.IsActive == true;

    public bool SelectedIsInactive => SelectedRecord?.IsActive == false;

    /// <summary>Dar de baja y reactivar: solo el administrador (el cobrador registra y corrige).</summary>
    public bool CanManage => PadronDirectory.CanManage(Session);

    public bool ShowDeactivate => CanManage && SelectedIsActive;

    public bool ShowActivate => CanManage && SelectedIsInactive;

    public bool ShowRecordActions => IsEditing && !IsDeactivating;

    public bool CanDiscard => SelectedState == RowState.Rejected && SelectedRecord?.ServerUpdatedAt is null;

    /// <summary>Qué pasa con lo que depende de este registro al darlo de baja.</summary>
    public virtual string DeactivationHint => "No se borra: sus datos y su historial se conservan, y puede reactivarse después.";

    public string? InactiveLabel => SelectedRecord is { IsActive: false } r
        ? "Dado de baja" + (r.DeactivatedAt is { } at ? $" el {at.ToLocalTime():dd/MM/yyyy}" : "") + (r.DeactivationReason is { } why ? $". Motivo: {why}." : ".")
        : null;

    partial void OnSearchChanged(string value) => Reload();

    partial void OnStatusFilterChanged(StatusOption value) => Reload();

    private void Reload()
    {
        Page = 1;
        _ = RefreshAsync();
    }

    public abstract Task RefreshAsync();

    /// <param name="noun">"familias", "habitantes"…</param>
    /// <param name="registered">"registradas" o "registrados", según el sustantivo.</param>
    protected void SetPage<T>(PadronPage<T> result, string noun, string registered)
    {
        Page = result.Page;
        TotalPages = result.TotalPages;
        PageLabel = $"Página {result.Page} de {result.TotalPages} · {result.Total} {noun}";
        EmptyMessage = result.Total > 0 ? null
            : string.IsNullOrWhiteSpace(Search) && StatusFilter.Value == PadronStatus.Active
                ? $"Todavía no hay {noun} {registered}. Pulse el botón + para agregar."
                : "No hay registros que coincidan con la búsqueda.";
    }

    /// <summary>Notifica todo lo que depende del registro elegido.</summary>
    protected void OnSelectionChanged()
    {
        OnPropertyChanged(nameof(IsEditing));
        OnPropertyChanged(nameof(SelectedIsActive));
        OnPropertyChanged(nameof(SelectedIsInactive));
        OnPropertyChanged(nameof(ShowDeactivate));
        OnPropertyChanged(nameof(ShowActivate));
        OnPropertyChanged(nameof(ShowRecordActions));
        OnPropertyChanged(nameof(CanDiscard));
        OnPropertyChanged(nameof(InactiveLabel));
        OnPropertyChanged(nameof(DeactivationHint));
        DiscardCommand.NotifyCanExecuteChanged();
        IsDeactivating = false;
        DebtWarning = null;
    }

    protected void OpenForm()
    {
        Message = null;
        IsDeactivating = false;
        DebtWarning = null;
        IsFormOpen = true;
    }

    [RelayCommand]
    protected virtual void CloseForm()
    {
        IsFormOpen = false;
        IsDeactivating = false;
        DebtWarning = null;
        Message = null;
    }

    [RelayCommand]
    private void StartDeactivate()
    {
        DeactivationReason = "";
        DebtWarning = null;
        Message = null;
        IsDeactivating = true;
    }

    [RelayCommand]
    private void CancelDeactivate()
    {
        IsDeactivating = false;
        DebtWarning = null;
    }

    [RelayCommand]
    private async Task ConfirmDeactivateAsync()
    {
        if (SelectedRecord is not { } record)
        {
            return;
        }

        var result = await Padron.DeactivateAsync(Session, EntityName, record.Id, DeactivationReason, confirmDebt: HasDebtWarning);
        if (result.Confirmation == ConfirmationKind.Debt)
        {
            DebtWarning = result.ConfirmationMessage;
            return;
        }

        await AfterChangeAsync(result, DeactivatedText());
    }

    [RelayCommand]
    private async Task ActivateAsync()
    {
        if (SelectedRecord is { } record)
        {
            await AfterChangeAsync(await Padron.ActivateAsync(Session, EntityName, record.Id), ActivatedText());
        }
    }

    [RelayCommand(CanExecute = nameof(CanDiscard))]
    private async Task DiscardAsync()
    {
        if (SelectedRecord is { } record)
        {
            await AfterChangeAsync(await Padron.DiscardRejectedAsync(Session, EntityName, record.Id), "Alta rechazada descartada.");
        }
    }

    [RelayCommand]
    private Task SaveAsync() => SaveCoreAsync();

    /// <summary>Guarda el alta o la edición del panel.</summary>
    protected abstract Task SaveCoreAsync();

    protected abstract string DeactivatedText();

    protected abstract string ActivatedText();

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

    /// <summary>Cierra el panel, avisa y actualiza las tres pestañas (los cambios se reflejan entre ellas).</summary>
    protected async Task<bool> AfterChangeAsync(PadronResult result, string success)
    {
        if (!result.Success)
        {
            Message = result.Error ?? result.ConfirmationMessage;
            FormAlertViewModel.Current.ShowError(Message);
            return false;
        }

        var text = result.Notice is null ? success : $"{success} {result.Notice}";
        Notice = Connection.IsOnline ? text : text + " Se enviará cuando haya internet.";
        CloseForm();
        await Owner.RefreshAsync();
        await Connection.RefreshPendingAsync();

        if (Connection.IsOnline)
        {
            _ = Connection.SyncNowCommand.ExecuteAsync(null);
        }

        return true;
    }
}

/// <summary>Estado de sincronización de una fila, para las etiquetas "Pendiente" y "No aceptado".</summary>
public abstract class PadronRowViewModel(PadronRecord record, RowState state, string? message)
{
    public RowState State { get; } = state;

    public string? Message { get; } = message;

    public bool IsActive => record.IsActive;

    public string ActiveLabel => record.IsActive ? "Activo" : "De baja";

    public bool IsPending => State == RowState.Pending;

    public bool IsRejected => State == RowState.Rejected;
}
