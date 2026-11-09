using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Sinagua.Core.Auth;
using Sinagua.Core.Ingresos;
using Sinagua.Core.Movements;
using Sinagua.Core.Padron;
using Sinagua.Core.Sync;

namespace Sinagua.Desktop.ViewModels;

/// <summary>
/// Una categoría (fondo) con su saldo en la lista desplegable; la primera es "Todas las categorías".
/// Se actualiza en su lugar (<see cref="Update"/>) para que la lista no pierda lo que está elegido.
/// </summary>
public class CategoriaCardViewModel(CategoriaRow? row, long totalCents = 0, int count = 0) : ObservableObject
{
    private long totalCents = totalCents;
    private int count = count;

    public CategoriaRow? Row { get; private set; } = row;

    public void Update(CategoriaRow? newRow, long newTotal, int newCount)
    {
        Row = newRow;
        totalCents = newTotal;
        count = newCount;
        OnPropertyChanged(string.Empty);
    }

    public Guid? Id => Row?.Categoria.Id;

    public bool IsAll => Row is null;

    public string Name => Row?.Categoria.Name ?? "Todas las categorías";

    public string Saldo => PadronDirectory.Money(Row?.SaldoCents ?? totalCents);

    public string Detalle
    {
        get
        {
            var n = Row?.Ingresos ?? count;
            var ingresos = n == 1 ? "1 ingreso" : $"{n} ingresos";
            return Row is { Categoria.IsActive: false } ? $"{ingresos} · ya no se usa" : ingresos;
        }
    }

    public bool IsInactive => Row is { Categoria.IsActive: false };

    public bool CanEdit => Row is not null;

    public bool IsPending => Row?.State == RowState.Pending;

    public bool IsRejected => Row?.State == RowState.Rejected;

    public string? Message => Row?.Message;
}

public class IngresoRowViewModel(IngresoRow row)
{
    public IngresoRow Row { get; } = row;

    public string Fecha => IngresosDirectory.DateLabel(row.Ingreso.ReceivedOn);

    public string Categoria => row.Categoria;

    public string Nota => row.Ingreso.Note ?? "";

    public bool HasNota => !string.IsNullOrEmpty(row.Ingreso.Note);

    public string Registro => row.RecordedByName is { } name ? $"Registró: {name}" : "";

    public string Monto => PadronDirectory.Money(row.Ingreso.AmountCents);

    public bool IsVoided => row.Ingreso.IsVoided;

    public string? VoidReason => row.Ingreso.VoidReason is { } r ? $"Anulado. Motivo: {r}" : null;

    public bool IsPending => row.State == RowState.Pending;

    public bool IsRejected => row.State == RowState.Rejected;

    public string? Message => row.Message;
}

public enum IngresosForm
{
    None,
    NuevoIngreso,
    Ingreso,
    Categoria,
}

/// <summary>
/// Ingresos extras (M8): la comunidad crea las categorías que necesite (Baños comunitarios,
/// Renta del salón…) y cada una lleva su saldo. Arriba las categorías (clic = filtrar), abajo
/// los ingresos; el "+" registra uno. Un ingreso mal registrado se anula con motivo.
/// </summary>
public partial class IngresosViewModel : ViewModelBase
{
    /// <summary>La pantalla Dinero que la contiene (pone las pestañas Entradas / Salidas), si la hay.</summary>
    public DineroViewModel? Owner { get; set; }

    private readonly IngresosDirectory _ingresos;
    private readonly MovementVoider _voider;
    private readonly UserSession _session;
    private readonly ConnectionStatusViewModel _connection;
    private bool _refreshing;

    [ObservableProperty]
    private CategoriaCardViewModel? _selectedCategoria;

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
    [NotifyPropertyChangedFor(nameof(IsFormOpen), nameof(IsNuevoIngreso), nameof(IsIngreso), nameof(IsCategoria), nameof(FormTitle), nameof(FormSubtitle), nameof(CanVoid))]
    private IngresosForm _form;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FormTitle), nameof(FormSubtitle), nameof(CanVoid))]
    private IngresoRowViewModel? _selected;

    [ObservableProperty]
    private string? _notice;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMessage))]
    private string? _message;

    // Nuevo ingreso
    [ObservableProperty]
    private PadronOption? _formCategoria;

    [ObservableProperty]
    private string _formAmount = "";

    [ObservableProperty]
    private DateOnly? _formDate;

    [ObservableProperty]
    private string _formNote = "";

    // Categoría
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FormTitle), nameof(FormSubtitle))]
    private CategoriaCardViewModel? _editingCategoria;

    [ObservableProperty]
    private string _formName = "";

    [ObservableProperty]
    private string _formDescription = "";

    [ObservableProperty]
    private bool _formActive = true;

    // Anular
    [ObservableProperty]
    private string _voidReason = "";

    public IngresosViewModel(IngresosDirectory ingresos, MovementVoider voider, UserSession session, ConnectionStatusViewModel connection, SyncService sync)
    {
        _ingresos = ingresos;
        _voider = voider;
        _session = session;
        _connection = connection;
        sync.Completed += (_, _) => Dispatcher.UIThread.Post(() => _ = RefreshAsync());
        _ = RefreshAsync();
    }

    public ObservableCollection<CategoriaCardViewModel> Categorias { get; } = [];

    /// <summary>Categorías que se usan, para elegir al registrar un ingreso.</summary>
    public ObservableCollection<PadronOption> ActiveCategorias { get; } = [];

    public ObservableCollection<IngresoRowViewModel> Rows { get; } = [];

    public bool HasCategorias => Categorias.Count > 1;

    public bool HasNoCategorias => !HasCategorias;

    /// <summary>Los fondos (categorías) los crea y cambia solo el administrador.</summary>
    public bool IsAdmin => _session.Panel == Panels.Admin;

    public bool CanCreateFirstCategoria => IsAdmin && HasNoCategorias;

    public bool CanEditCategoria => IsAdmin && SelectedCategoria?.CanEdit == true;

    public bool IsFormOpen
    {
        get => Form != IngresosForm.None;
        set
        {
            if (!value) Form = IngresosForm.None;
        }
    }

    public bool IsNuevoIngreso => Form == IngresosForm.NuevoIngreso;

    public bool IsIngreso => Form == IngresosForm.Ingreso;

    public bool IsCategoria => Form == IngresosForm.Categoria;

    public bool IsNewCategoria => EditingCategoria is null;

    public bool HasMessage => Message is not null;

    public bool CanVoid => Form == IngresosForm.Ingreso && Selected is { IsVoided: false } && IsAdmin;

    public string? EditingSaldo => EditingCategoria is { } c ? $"En este fondo hay {c.Saldo} ({c.Detalle})." : null;

    public string FormTitle => Form switch
    {
        IngresosForm.NuevoIngreso => "Registrar ingreso",
        IngresosForm.Ingreso => Selected is { } s ? $"Ingreso de {s.Monto}" : "Ingreso",
        IngresosForm.Categoria => EditingCategoria is { } c ? c.Name : "Nueva categoría",
        _ => "",
    };

    public string? FormSubtitle => Form switch
    {
        IngresosForm.NuevoIngreso => "Dinero que entra a la comunidad además de las cuotas del agua.",
        IngresosForm.Ingreso => Selected is { } s ? $"{s.Categoria} · {s.Fecha}" : null,
        IngresosForm.Categoria => EditingCategoria is null
            ? "Cada categoría guarda su propio dinero, por ejemplo «Baños comunitarios» o «Renta del salón»."
            : "Puede cambiar el nombre o dejar de usarla; lo registrado se conserva.",
        _ => null,
    };

    partial void OnSelectedCategoriaChanged(CategoriaCardViewModel? value)
    {
        OnPropertyChanged(nameof(CanEditCategoria));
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

    partial void OnSelectedChanged(IngresoRowViewModel? value)
    {
        if (value is null || _refreshing)
        {
            return;
        }

        VoidReason = "";
        Message = null;
        Form = IngresosForm.Ingreso;
    }

    partial void OnEditingCategoriaChanged(CategoriaCardViewModel? value)
    {
        OnPropertyChanged(nameof(IsNewCategoria));
        OnPropertyChanged(nameof(EditingSaldo));
    }

    public async Task RefreshAsync()
    {
        var categorias = await _ingresos.CategoriasAsync(_session);
        var filterId = SelectedCategoria?.Id;

        _refreshing = true;
        long total = categorias.Sum(c => c.SaldoCents);
        var count = categorias.Sum(c => c.Ingresos);
        if (Categorias.Select(c => c.Id).SequenceEqual(categorias.Select(c => (Guid?)c.Categoria.Id).Prepend(null)))
        {
            // Mismas categorías: se actualizan en su lugar y la lista sigue mostrando la elegida.
            Categorias[0].Update(null, total, count);
            for (var i = 0; i < categorias.Count; i++)
            {
                Categorias[i + 1].Update(categorias[i], 0, 0);
            }
        }
        else
        {
            SelectedCategoria = null;
            Categorias.Clear();
            Categorias.Add(new CategoriaCardViewModel(null, total, count));
            foreach (var c in categorias)
            {
                Categorias.Add(new CategoriaCardViewModel(c));
            }
        }
        SelectedCategoria = Categorias.FirstOrDefault(c => c.Id == filterId) ?? Categorias[0];

        ActiveCategorias.Clear();
        foreach (var c in categorias.Where(c => c.Categoria.IsActive))
        {
            ActiveCategorias.Add(new PadronOption(c.Categoria.Id, c.Categoria.Name));
        }
        _refreshing = false;
        OnPropertyChanged(nameof(HasCategorias));
        OnPropertyChanged(nameof(HasNoCategorias));
        OnPropertyChanged(nameof(CanCreateFirstCategoria));

        var page = await _ingresos.ListAsync(_session, SelectedCategoria?.Id, Search, Page);
        var selectedId = Selected?.Row.Ingreso.Id;
        _refreshing = true;
        Rows.Clear();
        foreach (var row in page.Rows)
        {
            Rows.Add(new IngresoRowViewModel(row));
        }
        Selected = Form == IngresosForm.Ingreso && selectedId is not null ? Rows.FirstOrDefault(r => r.Row.Ingreso.Id == selectedId) : null;
        _refreshing = false;

        Page = page.Page;
        TotalPages = page.TotalPages;
        PageLabel = $"Página {page.Page} de {page.TotalPages} · {page.Total} ingresos";
        // El saldo de cada categoría ya está en su tarjeta; aquí solo la suma de lo que se buscó.
        Resumen = string.IsNullOrWhiteSpace(Search) ? "" : $"Suma de lo encontrado: {PadronDirectory.Money(page.TotalCents)}";
        EmptyMessage = page.Total > 0 ? null
            : HasNoCategorias ? "Primero cree una categoría, por ejemplo «Baños comunitarios»."
            : !string.IsNullOrWhiteSpace(Search) ? "No hay ingresos que coincidan con la búsqueda."
            : "Todavía no hay ingresos. Pulse + para registrar uno.";
    }

    [RelayCommand]
    private void NewIngreso()
    {
        if (HasNoCategorias)
        {
            NewCategoria();
            Message = "Antes de registrar un ingreso, cree su categoría.";
            return;
        }

        Selected = null;
        Message = null;
        FormCategoria = SelectedCategoria is { IsAll: false, IsInactive: false } cat
            ? ActiveCategorias.FirstOrDefault(c => c.Id == cat.Id)
            : ActiveCategorias.Count == 1 ? ActiveCategorias[0] : null;
        FormAmount = "";
        FormDate = _ingresos.Today;
        FormNote = "";
        Form = IngresosForm.NuevoIngreso;
    }

    [RelayCommand]
    private void NewCategoria()
    {
        Selected = null;
        Message = null;
        EditingCategoria = null;
        FormName = "";
        FormDescription = "";
        FormActive = true;
        Form = IngresosForm.Categoria;
    }

    [RelayCommand]
    private void EditCategoria(CategoriaCardViewModel? card)
    {
        if (card?.Row is not { } row)
        {
            return;
        }

        Selected = null;
        Message = null;
        EditingCategoria = card;
        FormName = row.Categoria.Name;
        FormDescription = row.Categoria.Description ?? "";
        FormActive = row.Categoria.IsActive;
        Form = IngresosForm.Categoria;
    }

    [RelayCommand]
    private async Task SaveAsync()
    {
        IngresoResult result;
        string notice;
        var check = Form == IngresosForm.NuevoIngreso
            ? FormCheck.New()
                .When(FormCategoria is null, "FormCategoria", "Elija la categoría del ingreso.")
                .Money(FormAmount, "FormAmount", "Escriba el monto")
                .When(FormDate is null, "FormDate", "Elija la fecha en que se recibió.")
            : FormCheck.New().Text(FormName, "FormName", "Escriba el nombre de la categoría.");
        if (check.Warn())
        {
            Message = check.First;
            return;
        }

        if (Form == IngresosForm.NuevoIngreso)
        {
            result = await _ingresos.RegisterAsync(_session, FormCategoria?.Id, FormAmount, FormDate, FormNote);
            var amount = Sinagua.Core.Cuotas.CuotasDirectory.ParseMoney(FormAmount) ?? 0;
            notice = $"Se registró un ingreso de {PadronDirectory.Money(amount)} en {FormCategoria?.Label}.";
        }
        else if (Form == IngresosForm.Categoria)
        {
            result = EditingCategoria?.Id is { } id
                ? await _ingresos.UpdateCategoriaAsync(_session, id, FormName, FormDescription, FormActive)
                : await _ingresos.CreateCategoriaAsync(_session, FormName, FormDescription);
            notice = EditingCategoria is null ? $"Se creó la categoría {FormName.Trim()}." : "Cambios guardados.";
        }
        else
        {
            return;
        }

        if (!result.Success)
        {
            Message = result.Error;
            FormAlertViewModel.Current.ShowError(result.Error);
            return;
        }

        var createdCategoria = Form == IngresosForm.Categoria && EditingCategoria is null ? result.Id : null;
        Message = null;
        Form = IngresosForm.None;
        Notice = _connection.IsOnline ? notice : $"{notice} Se enviará cuando haya internet.";
        await RefreshAsync();
        if (createdCategoria is { } newId && Categorias.FirstOrDefault(c => c.Id == newId) is { } card)
        {
            SelectedCategoria = card;
        }
        await AfterChangeAsync();
    }

    [RelayCommand]
    private async Task VoidAsync()
    {
        if (Selected is not { } row)
        {
            return;
        }

        var result = await _voider.VoidAsync<LocalIngreso>(_session, row.Row.Ingreso.Id, VoidReason);
        if (!result.Success)
        {
            Message = result.Error;
            return;
        }

        Message = null;
        Form = IngresosForm.None;
        Notice = $"Se anuló el ingreso de {row.Monto} en {row.Categoria}; ya no cuenta en su saldo."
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
        Form = IngresosForm.None;
        Selected = null;
        EditingCategoria = null;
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
