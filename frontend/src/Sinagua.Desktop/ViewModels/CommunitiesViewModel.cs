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
using Sinagua.Core.Users;

namespace Sinagua.Desktop.ViewModels;

/// <summary>
/// Superadministrador: tabla de comunidades (buscador, filtros Todas | Activas | Inactivas),
/// menú por fila (cambiar administrador con PIN, activar o desactivar) y alta de comunidades.
/// Al darle clic a una comunidad se abre su detalle con los reportes de la app.
/// Requiere conexión (no hay datos de comunidad en el equipo del superadministrador).
/// </summary>
public partial class CommunitiesViewModel : ViewModelBase
{
    private readonly ISinaguaApi _api;
    private readonly List<CommunityRowViewModel> _all = [];

    [ObservableProperty] private string _name = "";
    [ObservableProperty] private string _state = "Guanajuato";
    [ObservableProperty] private string _municipality = "";
    [ObservableProperty] private string _zone = "";
    [ObservableProperty] private string _locality = "";
    [ObservableProperty] private string _contactPhone = "";
    [ObservableProperty] private string _contactEmail = "";

    [ObservableProperty] private string _adminGivenNames = "";
    [ObservableProperty] private string _adminPaternalSurname = "";
    [ObservableProperty] private string _adminMaternalSurname = "";
    [ObservableProperty] private string _adminPhone = "";
    [ObservableProperty] private string _adminAddress = "";
    [ObservableProperty] private string _adminEmail = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMessage))]
    private string? _message;

    [ObservableProperty] private bool _messageIsError;

    /// <summary>Confirmación sobre la tabla.</summary>
    [ObservableProperty] private string? _notice;

    [ObservableProperty] private bool _isFormOpen;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CreateCommand))]
    private bool _isBusy;

    [ObservableProperty] private string _listStatus = "Cargando comunidades…";

    [ObservableProperty] private string _search = "";

    /// <summary>"todas", "activas" o "inactivas".</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsFilterAll), nameof(IsFilterActive), nameof(IsFilterInactive))]
    private string _filter = "todas";

    /// <summary>Detalle de la comunidad abierta (al darle clic en la tabla); null si se ve la tabla.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDetailOpen))]
    private CommunityDetailViewModel? _detail;

    /// <summary>Fila elegida en la tabla: abre su detalle y se vuelve a limpiar.</summary>
    [ObservableProperty] private CommunityRowViewModel? _selectedRow;

    public bool IsDetailOpen => Detail is not null;

    partial void OnSelectedRowChanged(CommunityRowViewModel? value)
    {
        if (value is null) return;
        OpenDetail(value);
        SelectedRow = null;
    }

    /// <summary>Abre el detalle de una comunidad: datos, personas, familias y reportes.</summary>
    public void OpenDetail(CommunityRowViewModel row)
    {
        IsFormOpen = false;
        Notice = null;
        Detail = new CommunityDetailViewModel(_api, this, row);
        _ = Detail.LoadAsync();
    }

    internal void CloseDetail() => Detail = null;

    /// <summary>Pantalla para comparar todas las comunidades; null si no está abierta.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsCompareOpen), nameof(IsTableVisible), nameof(IsCompareVisible))]
    private CommunitiesCompareViewModel? _compare;

    public bool IsCompareOpen => Compare is not null;

    /// <summary>La tabla se ve cuando no hay detalle ni comparación abiertos.</summary>
    public bool IsTableVisible => Detail is null && Compare is null;

    /// <summary>La comparación se ve si está abierta y no hay un detalle encima.</summary>
    public bool IsCompareVisible => Compare is not null && Detail is null;

    partial void OnDetailChanged(CommunityDetailViewModel? value)
    {
        OnPropertyChanged(nameof(IsTableVisible));
        OnPropertyChanged(nameof(IsCompareVisible));
    }

    [RelayCommand]
    private void OpenCompare()
    {
        IsFormOpen = false;
        Notice = null;
        Compare = new CommunitiesCompareViewModel(_api, this);
        _ = Compare.LoadAsync();
    }

    internal void CloseCompare() => Compare = null;

    /// <summary>Desde la comparación: abre el detalle de esa comunidad (al volver regresa a la comparación).</summary>
    internal void OpenDetailById(Guid id)
    {
        if (_all.FirstOrDefault(r => r.Community.Id == id) is { } row)
        {
            OpenDetail(row);
        }
    }

    public CommunitiesViewModel(ISinaguaApi api)
    {
        _api = api;
        Dialog = new CommunityDialogViewModel(api, this);
        _ = RefreshAsync();
    }

    /// <summary>Filas visibles (después del buscador y el filtro).</summary>
    public ObservableCollection<CommunityRowViewModel> Communities { get; } = [];

    /// <summary>Ventana emergente: cambiar administrador, PIN de seguridad, activar o desactivar.</summary>
    public CommunityDialogViewModel Dialog { get; }

    public bool HasMessage => Message is not null;

    public bool HasRows => Communities.Count > 0;

    public bool IsFilterAll { get => Filter == "todas"; set { if (value) Filter = "todas"; } }

    public bool IsFilterActive { get => Filter == "activas"; set { if (value) Filter = "activas"; } }

    public bool IsFilterInactive { get => Filter == "inactivas"; set { if (value) Filter = "inactivas"; } }

    partial void OnSearchChanged(string value) => ApplyFilter();

    partial void OnFilterChanged(string value) => ApplyFilter();

    [RelayCommand]
    public async Task RefreshAsync()
    {
        try
        {
            var list = await _api.ListCommunitiesAsync();
            _all.Clear();
            _all.AddRange(list.Select(c => new CommunityRowViewModel(c, this)));
            ApplyFilter();
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            ListStatus = "Sin conexión: la gestión de comunidades requiere internet.";
        }
        catch (ApiException ex)
        {
            ListStatus = ex.Message;
        }
    }

    /// <summary>Busca por nombre, ubicación o administrador, sin importar acentos ni mayúsculas.</summary>
    private void ApplyFilter()
    {
        var rows = _all.Where(r => Filter switch
            {
                "activas" => r.IsActive,
                "inactivas" => !r.IsActive,
                _ => true,
            })
            .Where(r => PadronDirectory.SearchMatches(Search, r.SearchText))
            .ToList();

        Communities.Clear();
        foreach (var row in rows)
        {
            Communities.Add(row);
        }
        OnPropertyChanged(nameof(HasRows));

        var total = _all.Count;
        ListStatus = total == 0
            ? "Todavía no hay comunidades."
            : rows.Count == total
                ? (total == 1 ? "1 comunidad" : $"{total} comunidades")
                : $"{rows.Count} de {total} comunidades";
    }

    internal void OpenChangeAdmin(CommunityRowViewModel row) => _ = Dialog.OpenChangeAdminAsync(row);

    internal void OpenToggleActive(CommunityRowViewModel row) => _ = Dialog.OpenToggleActiveAsync(row);

    internal void OpenInvite(CommunityRowViewModel row) => Dialog.OpenInvite(row);

    [RelayCommand]
    private void OpenPin() => _ = Dialog.OpenPinAsync(null);

    /// <summary>Después de guardar en la ventana emergente: aviso y lista al día.</summary>
    internal async Task AfterDialogAsync(string notice)
    {
        Notice = notice;
        await RefreshAsync();
        if (Detail is { } detail)
        {
            detail.Notice = notice;
            await detail.ReloadAsync(_all.FirstOrDefault(r => r.Community.Id == detail.CommunityId));
        }
    }

    [RelayCommand]
    private void New()
    {
        Clear();
        Message = null;
        IsFormOpen = true;
    }

    [RelayCommand]
    private void CloseForm()
    {
        IsFormOpen = false;
        Message = null;
    }

    private bool CanCreate() => !IsBusy;

    [RelayCommand(CanExecute = nameof(CanCreate))]
    private async Task CreateAsync()
    {
        var error = Validate(out var admin);
        if (error is not null)
        {
            Show(error, isError: true);
            FormAlertViewModel.Current.ShowError(error);
            return;
        }

        IsBusy = true;
        try
        {
            var created = await _api.CreateCommunityAsync(new CreateCommunityRequest(
                Registration.Clean(Name), Registration.Clean(State), Registration.Clean(Municipality),
                Registration.Clean(Locality), Registration.NormalizePhone(ContactPhone),
                string.IsNullOrWhiteSpace(ContactEmail) ? null : ContactEmail.Trim(),
                new NewAdminRequest(admin.GivenNames, admin.PaternalSurname, admin.MaternalSurname,
                    admin.Phone, admin.Address, AdminEmail.Trim().ToLowerInvariant(), null),
                Registration.Clean(Zone) is { Length: > 0 } zone ? zone : null));

            Notice = $"Comunidad «{created.Name}» registrada. Le enviamos a {AdminEmail.Trim().ToLowerInvariant()} un PIN para activar su cuenta de administrador.";
            CloseForm();
            Clear();
            await RefreshAsync();
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            Show("Sin conexión: para registrar una comunidad se necesita internet.", isError: true);
        }
        catch (ApiException ex)
        {
            Show(ex.Describe(), isError: true);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private string? Validate(out PersonForm admin)
    {
        admin = Registration.Normalize(new PersonForm(AdminGivenNames, AdminPaternalSurname, AdminMaternalSurname, AdminPhone, AdminAddress));

        if (Registration.Clean(Name).Length == 0) return "El nombre de la comunidad es obligatorio.";
        if (Registration.Clean(State).Length == 0) return "El estado es obligatorio.";
        if (Registration.Clean(Municipality).Length == 0) return "El municipio es obligatorio.";
        if (Registration.Clean(Locality).Length < 3) return "La localidad o dirección es obligatoria.";
        var phone = Registration.NormalizePhone(ContactPhone);
        if (phone.Length == 0) return "El teléfono de contacto es obligatorio.";
        if (phone.Length != Registration.PhoneDigits) return "El teléfono de contacto debe tener 10 dígitos.";
        if (!string.IsNullOrWhiteSpace(ContactEmail) && !Registration.IsEmail(ContactEmail.Trim())) return "El correo de contacto no es válido.";

        var personError = Registration.Validate(admin);
        if (personError is not null) return "Administrador: " + personError;
        if (!Registration.IsEmail(AdminEmail.Trim().ToLowerInvariant())) return "Administrador: el correo no es válido.";

        return null;
    }

    private void Show(string message, bool isError)
    {
        Message = message;
        MessageIsError = isError;
    }

    private void Clear()
    {
        Name = Municipality = Zone = Locality = ContactPhone = ContactEmail = "";
        State = "Guanajuato";
        AdminGivenNames = AdminPaternalSurname = AdminMaternalSurname = AdminPhone = AdminAddress = AdminEmail = "";
    }
}
