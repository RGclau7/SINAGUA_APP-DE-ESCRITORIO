using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Sinagua.Core.Auth;
using Sinagua.Core.Cobradores;
using Sinagua.Core.Padron;
using Sinagua.Core.Sync;

namespace Sinagua.Desktop.ViewModels;

public class CobradorRowViewModel(CobradorRow row)
{
    public Guid Id => row.Cobrador.Id;

    public string Name => row.Cobrador.Name;

    public string Initials => Initial.Of(row.Cobrador.Name);

    public string Phone => row.Cobrador.Phone is { Length: 10 } p ? $"{p[..3]} {p[3..6]} {p[6..]}" : row.Cobrador.Phone;

    public int Viviendas => row.Viviendas;

    public string ViviendasLabel => row.Viviendas switch
    {
        0 => "Sin viviendas",
        1 => "1 vivienda",
        _ => $"{row.Viviendas} viviendas",
    };

    public bool IsActive => row.Cobrador.IsActive;

    public string ActiveLabel => row.Cobrador.IsActive ? "Activo" : "Desactivado";

    /// <summary>Desactivado pero todavía con viviendas: hay que pasarlas a otro cobrador.</summary>
    public bool NeedsReassign => !row.Cobrador.IsActive && row.Viviendas > 0;
}

public class AsignadaRowViewModel(AsignadaRow row)
{
    public Guid Id => row.Asignacion.Id;

    public string Address => row.Vivienda.Label;

    public string Familias => row.Familias.Count == 0 ? "Sin familias" : string.Join(", ", row.Familias);

    public string Since => $"Desde {DateTime.Parse(row.Asignacion.StartsOn, System.Globalization.CultureInfo.InvariantCulture):dd/MM/yyyy}";

    public bool IsPending => row.State == RowState.Pending;
}

public partial class ViviendaOptionViewModel(ViviendaOption option) : ObservableObject
{
    [ObservableProperty]
    private bool _isChecked;

    public Guid Id => option.Vivienda.Id;

    public string Address => option.Vivienda.Label;

    public string Familias => option.Familias.Count == 0 ? "Sin familias" : string.Join(", ", option.Familias);

    public string? Current => option.CobradorName is { } name ? $"Ahora: {name}" : null;

    public bool HasCurrent => option.CobradorName is not null;

    public Guid? CobradorId => option.CobradorId;
}

/// <summary>
/// Cobradores y asignación de viviendas (M6). Clic en un cobrador (o el "+") abre el panel para
/// ver sus viviendas, quitarle alguna, asignarle más o pasarlas todas a otro cobrador.
/// </summary>
public partial class CobradoresViewModel : ViewModelBase
{
    private readonly AsignacionesDirectory _asignaciones;
    private readonly UserSession _session;
    private readonly ConnectionStatusViewModel _connection;
    private bool _refreshing;

    [ObservableProperty]
    private CobradorRowViewModel? _selected;

    /// <summary>Cobrador elegido en el panel.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FormTitle), nameof(FormSubtitle), nameof(HasCobrador), nameof(OtherCobradores))]
    private CobradorRowViewModel? _formCobrador;

    [ObservableProperty]
    private bool _isFormOpen;

    [ObservableProperty]
    private string? _notice;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMessage))]
    private string? _message;

    [ObservableProperty]
    private string _viviendaSearch = "";

    [ObservableProperty]
    private bool _onlyWithoutCobrador = true;

    [ObservableProperty]
    private CobradorRowViewModel? _reassignTo;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AssignLabel))]
    [NotifyCanExecuteChangedFor(nameof(AssignCommand))]
    private int _checkedCount;

    public CobradoresViewModel(AsignacionesDirectory asignaciones, UserSession session, ConnectionStatusViewModel connection, SyncService sync)
    {
        _asignaciones = asignaciones;
        _session = session;
        _connection = connection;
        sync.Completed += (_, _) => Dispatcher.UIThread.Post(() => _ = RefreshAsync());
        _ = RefreshAsync();
    }

    public ObservableCollection<CobradorRowViewModel> Rows { get; } = [];

    public ObservableCollection<AsignadaRowViewModel> Assigned { get; } = [];

    public ObservableCollection<ViviendaOptionViewModel> Options { get; } = [];

    public IEnumerable<CobradorRowViewModel> ActiveCobradores => Rows.Where(r => r.IsActive);

    public IEnumerable<CobradorRowViewModel> OtherCobradores => Rows.Where(r => r.IsActive && r.Id != FormCobrador?.Id);

    public bool HasCobrador => FormCobrador is not null;

    public bool HasMessage => Message is not null;

    public string FormTitle => FormCobrador?.Name ?? "Asignar viviendas";

    public string FormSubtitle => FormCobrador is null
        ? "Elija el cobrador y marque las viviendas que va a cobrar."
        : $"{FormCobrador.ViviendasLabel} asignada(s). Cada vivienda tiene un solo cobrador a la vez.";

    public string AssignLabel => CheckedCount == 0 ? "Asignar seleccionadas" : $"Asignar {CheckedCount} vivienda(s)";

    public string? EmptyMessage => Rows.Count == 0 ? "No hay cobradores. Regístrelos en Usuarios y permisos con el rol Cobrador." : null;

    partial void OnSelectedChanged(CobradorRowViewModel? value)
    {
        if (value is null || _refreshing)
        {
            return;
        }

        Message = null;
        IsFormOpen = true;
        FormCobrador = value;
    }

    partial void OnFormCobradorChanged(CobradorRowViewModel? value) => _ = LoadPanelAsync();

    partial void OnViviendaSearchChanged(string value) => _ = LoadOptionsAsync();

    partial void OnOnlyWithoutCobradorChanged(bool value) => _ = LoadOptionsAsync();

    public async Task RefreshAsync()
    {
        var selectedId = FormCobrador?.Id;
        var rows = await _asignaciones.ListCobradoresAsync(_session);
        _refreshing = true;
        Rows.Clear();
        foreach (var row in rows)
        {
            Rows.Add(new CobradorRowViewModel(row));
        }
        _refreshing = false;
        OnPropertyChanged(nameof(EmptyMessage));
        OnPropertyChanged(nameof(ActiveCobradores));
        OnPropertyChanged(nameof(OtherCobradores));

        if (IsFormOpen)
        {
            // Vuelve a tomar el cobrador con sus números al día.
            FormCobrador = Rows.FirstOrDefault(r => r.Id == selectedId);
        }
    }

    private async Task LoadPanelAsync()
    {
        Assigned.Clear();
        if (FormCobrador is { } cobrador)
        {
            foreach (var row in await _asignaciones.AssignedAsync(_session, cobrador.Id))
            {
                Assigned.Add(new AsignadaRowViewModel(row));
            }
        }
        ReassignTo = null;
        await LoadOptionsAsync();
    }

    private async Task LoadOptionsAsync()
    {
        foreach (var option in Options)
        {
            option.PropertyChanged -= OnOptionChanged;
        }
        Options.Clear();
        foreach (var option in await _asignaciones.ViviendasAsync(_session, ViviendaSearch, OnlyWithoutCobrador))
        {
            if (FormCobrador is not null && option.CobradorId == FormCobrador.Id)
            {
                continue;
            }
            var vm = new ViviendaOptionViewModel(option);
            vm.PropertyChanged += OnOptionChanged;
            Options.Add(vm);
        }
        CheckedCount = 0;
    }

    private void OnOptionChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ViviendaOptionViewModel.IsChecked))
        {
            CheckedCount = Options.Count(o => o.IsChecked);
        }
    }

    [RelayCommand]
    private void New()
    {
        Selected = null;
        Message = null;
        IsFormOpen = true;
        FormCobrador = null;
        _ = LoadPanelAsync();
    }

    [RelayCommand]
    private void CloseForm()
    {
        IsFormOpen = false;
        Selected = null;
        Message = null;
    }

    private bool CanAssign() => CheckedCount > 0;

    [RelayCommand(CanExecute = nameof(CanAssign))]
    private async Task AssignAsync()
    {
        if (FormCobrador is null)
        {
            Message = "Elija el cobrador.";
            return;
        }

        var ids = Options.Where(o => o.IsChecked).Select(o => o.Id).ToList();
        var result = await _asignaciones.AssignAsync(_session, FormCobrador.Id, ids);
        await DoneAsync(result);
    }

    [RelayCommand]
    private async Task EndAsync(AsignadaRowViewModel? row)
    {
        if (row is not null)
        {
            await DoneAsync(await _asignaciones.EndAsync(_session, row.Id));
        }
    }

    [RelayCommand]
    private async Task ReassignAsync()
    {
        if (FormCobrador is null || ReassignTo is null)
        {
            Message = "Elija a qué cobrador pasar las viviendas.";
            return;
        }

        await DoneAsync(await _asignaciones.ReassignAllAsync(_session, FormCobrador.Id, ReassignTo.Id));
    }

    private async Task DoneAsync(AsignacionResult result)
    {
        if (!result.Success)
        {
            Message = result.Error;
            return;
        }

        Message = null;
        Notice = _connection.IsOnline ? result.Notice : result.Notice + " Se enviará cuando haya internet.";
        await RefreshAsync();
        await LoadPanelAsync();
        await _connection.RefreshPendingAsync();
        if (_connection.IsOnline)
        {
            _ = _connection.SyncNowCommand.ExecuteAsync(null);
        }
    }
}

// ---- Cobrador: sus viviendas ---------------------------------------------------------------

public class MiViviendaRowViewModel(MiViviendaRow row)
{
    public MiViviendaRow Row { get; } = row;

    public string Address => row.Vivienda.Label;

    public string? Reference => row.Vivienda.Reference;

    public bool HasReference => !string.IsNullOrEmpty(row.Vivienda.Reference);

    public string FamiliasLabel => row.Familias.Count == 0 ? "Sin familias" : string.Join(", ", row.Familias.Select(f => f.Name));

    public string HeadsLabel => string.Join(" · ", row.Familias.Where(f => f.HeadName is not null).Select(f => f.HeadPhone is { Length: 10 } p ? $"{f.HeadName} ({p[..3]} {p[3..6]} {p[6..]})" : f.HeadName));

    public string PendingLabel => row.PendingCents == 0 ? "Al corriente" : PadronDirectory.Money(row.PendingCents);

    public bool HasDebt => row.PendingCents > 0;

    public IReadOnlyList<MiFamiliaViewModel> Familias { get; } = row.Familias.Select(f => new MiFamiliaViewModel(f)).ToList();
}

public class MiFamiliaViewModel(MiFamilia f)
{
    public string Name => f.Name;

    public string Head => f.HeadName is null ? "Sin titular" : $"Titular: {f.HeadName}";

    public string Phone => f.HeadPhone is { Length: 10 } p ? $"{p[..3]} {p[3..6]} {p[6..]}" : "Sin teléfono";

    public string Pending => f.PendingCount switch
    {
        0 => "Al corriente",
        1 => $"1 pendiente · {PadronDirectory.Money(f.PendingCents)}",
        var n => $"{n} pendientes · {PadronDirectory.Money(f.PendingCents)}",
    };

    public bool HasDebt => f.PendingCount > 0;
}

/// <summary>El cobrador ve sus viviendas asignadas (también sin conexión). Solo consulta.</summary>
public partial class MisViviendasViewModel : ViewModelBase
{
    private readonly AsignacionesDirectory _asignaciones;
    private readonly UserSession _session;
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
    private MiViviendaRowViewModel? _selected;

    [ObservableProperty]
    private bool _isDetailOpen;

    public MisViviendasViewModel(AsignacionesDirectory asignaciones, UserSession session, SyncService sync)
    {
        _asignaciones = asignaciones;
        _session = session;
        sync.Completed += (_, _) => Dispatcher.UIThread.Post(() => _ = RefreshAsync());
        _ = RefreshAsync();
    }

    public ObservableCollection<MiViviendaRowViewModel> Rows { get; } = [];

    partial void OnSearchChanged(string value)
    {
        Page = 1;
        _ = RefreshAsync();
    }

    partial void OnSelectedChanged(MiViviendaRowViewModel? value)
    {
        if (value is not null && !_refreshing)
        {
            IsDetailOpen = true;
        }
    }

    public async Task RefreshAsync()
    {
        var page = await _asignaciones.MyViviendasAsync(_session, Search, Page);
        _refreshing = true;
        Rows.Clear();
        foreach (var row in page.Rows)
        {
            Rows.Add(new MiViviendaRowViewModel(row));
        }
        _refreshing = false;
        Page = page.Page;
        TotalPages = page.TotalPages;
        PageLabel = $"Página {page.Page} de {page.TotalPages} · {page.Total} viviendas";
        EmptyMessage = page.Total > 0 ? null
            : string.IsNullOrWhiteSpace(Search) ? "Todavía no tiene viviendas asignadas. Pida al administrador que se las asigne y sincronice."
            : "No hay viviendas que coincidan con la búsqueda.";
    }

    [RelayCommand]
    private void CloseDetail()
    {
        IsDetailOpen = false;
        Selected = null;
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
